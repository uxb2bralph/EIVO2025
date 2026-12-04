using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Linq;
using System.Data.SqlClient;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;



using ClosedXML.Excel;
using WebHome.Helper;
using WebHome.Models;
using WebHome.Models.ViewModel;
using ModelCore.Models.ViewModel;
using WebHome.Properties;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Schema.TurnKey.E0402;

using CommonLib.Utility;
using ModelCore.InvoiceManagement;
using Newtonsoft.Json;
using ModelCore.Helper;
using CsvHelper;
using CommonLib.Helper;
using Microsoft.AspNetCore.Authorization;
using CommonLib.Core.Utility;
using CommonLib.Core.Helper;
using WebHome.Helper.Security.Authorization;
using System.Xml;
using CommonLib.Core.Controllers;

namespace WebHome.Controllers.TrackCodeNo
{
    [Authorize]
    public class InvoiceNoController : SampleController<InvoiceItem>
    {
        public InvoiceNoController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        // GET: InvoiceNo
        public ActionResult MaintainInvoiceNoInterval()
        {
            return View("~/Views/InvoiceNo/MaintainInvoiceNoInterval.cshtml");
        }

        public ActionResult InquireInterval(InquireNoIntervalViewModel viewModel)
        {

            var profile = HttpContext.GetUser();
            ViewBag.ViewModel = viewModel;

            IQueryable<InvoiceNoInterval> items = viewModel.InquireInvoiceNoInterval(models!, profile)
                                                    .IncludeInvoiceNoIntervalListNavigations();
            return View("~/Views/InvoiceNo/Module/QueryResult.cshtml", items);
        }

        public ActionResult DownloadE0401([FromJsonOrForm] InquireNoIntervalViewModel viewModel)
        {
            var profile = HttpContext.GetUser();

            ViewBag.ViewModel = viewModel;

            //原本以 _dbInstance = false 阻止請求結束時釋放 DbContext，
            //供 DownloadE0401(.Query).cshtml 的 ProcessRequest.Run 續用；兩者已改為背景作業自建 DbContext，
            //這裡恢復正常釋放。
            IQueryable<InvoiceNoMainAssignment> items = viewModel.InquireHeaquarterNoAssignment(models!);
            if (items.Any())
            {
                return View("~/Views/InvoiceNo/Module/DownloadE0401.cshtml", items);
            }
            else
            {
                return View("~/Views/InvoiceNo/Module/DownloadE0401Query.cshtml", viewModel.InquireInvoiceNoInterval(models!, profile));
            }

        }

        public ActionResult InquireVacantNo(InquireNoIntervalViewModel viewModel)
        {
            var profile = HttpContext.GetUser();

            ViewBag.ViewModel = viewModel;

            //if (!viewModel.SellerID.HasValue)
            //{
            //    ModelState.AddModelError("SellerID", "請選擇開立人!!");
            //}

            if (!viewModel.Year.HasValue)
            {
                ModelState.AddModelError("Year", "請選擇年份!!");
            }

            if (!viewModel.PeriodNo.HasValue)
            {
                ModelState.AddModelError("PeriodNo", "請選擇期別!!");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            IQueryable<Organization> orgItems;
            if (viewModel.SellerID.HasValue)
            {
                if (viewModel.BranchRelation == true)
                {
                    var branchRelation = models.GetTable<InvoiceIssuerAgent>()
                                .Where(a => a.RelationType == (int)InvoiceIssuerAgent.RelationTypeEnum.MasterBranch)
                                .Where(r => r.AgentID == viewModel.SellerID);
                    orgItems = models.GetTable<Organization>()
                                    .Where(o => o.CompanyID == viewModel.SellerID
                                        || branchRelation.Any(r => r.IssuerID == o.CompanyID));
                }
                else
                {
                    orgItems = models.GetTable<Organization>().Where(o => o.CompanyID == viewModel.SellerID);
                }
            }
            else
            {
                orgItems = profile.InitializeOrganizationQuery(models);
            }

            var items = models.GetTable<InvoiceTrackCode>()
                .Where(t => t.Year == viewModel.Year)
                .Where(t => t.PeriodNo == viewModel.PeriodNo)
                .Join(models.GetTable<UnassignedInvoiceNo>()
                        .Join(orgItems, n => n.SellerID, o => o.CompanyID, (n, o) => n),
                    t => t.TrackID, n => n.TrackID, (t, n) => n);

            return View("~/Views/InvoiceNo/VacantNo/QueryResult.cshtml", items);
        }

        public ActionResult DownloadVacantNo(InquireNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)InquireVacantNo(viewModel);
            if (!ModelState.IsValid)
            {
                return result;
            }

            IQueryable<UnassignedInvoiceNo> items = (IQueryable<UnassignedInvoiceNo>)result.Model;

            if (items.Count() == 0)
            {
                ViewBag.Message = "資料不存在!!";
                return View("~/Views/Shared/AlertMessage.cshtml");
            }

            return zipVacantNo(viewModel, items);

        }

        private ActionResult zipVacantNo(InquireNoIntervalViewModel viewModel, IQueryable<UnassignedInvoiceNo> vacantNoItems)
        {
            String temp = Startup.MapPath("~/temp");
            if (!Directory.Exists(temp))
            {
                Directory.CreateDirectory(temp);
            }
            String outFile = Path.Combine(temp, Guid.NewGuid().ToString() + ".zip");
            using (var zipOut = System.IO.File.Create(outFile))
            {
                using (ZipArchive zip = new ZipArchive(zipOut, ZipArchiveMode.Create))
                {
                    int count = 1;
                    //先具現化：迴圈內會對 models 另外查詢 Organization/InvoiceTrackCode，
                    //若 vacantNoItems 仍是未具現化的 IQueryable，GroupBy 會在 DB 端執行，
                    //與迴圈內的查詢共用同一條連線的開啟中 DataReader 而出錯。
                    var items = vacantNoItems.AsNoTracking().ToList()
                        .GroupBy(r => new { r.SellerID, r.TrackID });

                    foreach (var item in items)
                    {
                        var orgItem = models.GetTable<Organization>().Where(o => o.CompanyID == item.Key.SellerID).First();
                        var trackCode = models.GetTable<InvoiceTrackCode>().Where(t => t.TrackID == item.Key.TrackID).First();

                        BranchTrackBlank blankItem = new BranchTrackBlank
                        {
                            Main = new Main
                            {
                                BranchBan = orgItem.OrganizationExtension.ExpirationDate.HasValue
                                    ? $"{orgItem.ReceiptNo}(註記停用:{orgItem.OrganizationExtension.ExpirationDate:yyyy/MM/dd})"
                                    : orgItem.ReceiptNo,
                                HeadBan = viewModel.BranchRelation == true
                                    ? orgItem.AsInvoiceIssuer.Where(a => a.RelationType == (int)InvoiceIssuerAgent.RelationTypeEnum.MasterBranch).FirstOrDefault()?.Agent.ReceiptNo ?? orgItem.ReceiptNo
                                    : orgItem.ReceiptNo,
                                YearMonth = String.Format("{0}{1:00}", trackCode.Year - 1911, trackCode.PeriodNo * 2),
                                InvoiceType = trackCode.InvoiceType == (byte)InvoiceTypeEnum.Item08 ? InvoiceTypeEnum.Item08 : InvoiceTypeEnum.Item07,
                                InvoiceTrack = trackCode.TrackCode
                            },
                        };

                        List<DetailsBranchTrackBlankItem> details = new List<DetailsBranchTrackBlankItem>();
                        var detailItems = item;
                        foreach (var blank in detailItems)
                        {
                            details.Add(new DetailsBranchTrackBlankItem
                            {
                                InvoiceBeginNo = String.Format("{0:00000000}", blank.InvoiceBeginNo),
                                InvoiceEndNo = String.Format("{0:00000000}", blank.InvoiceEndNo)
                            });
                        }

                        blankItem.Details = details.ToArray();

                        ZipArchiveEntry entry = zip.CreateEntry(String.Format("{0}{1:00}({2})-{3}.xml", trackCode.Year, trackCode.PeriodNo, orgItem.ReceiptNo, count++));
                        using (Stream outStream = entry.Open())
                        {
                            blankItem.ConvertToXml().Save(outStream);
                        }

                    }
                }
            }

            var result = new PhysicalFileResult(outFile, "application/octet-stream");
            result.FileDownloadName = "空白發票字軌.zip";
            return result;
        }

        public ActionResult DownloadVacantNoCsv(InquireNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)InquireVacantNo(viewModel);
            if (!ModelState.IsValid)
            {
                return result;
            }

            IQueryable<UnassignedInvoiceNo> items = (IQueryable<UnassignedInvoiceNo>)result.Model;

            if (items.Count() == 0)
            {
                ViewBag.Message = "資料不存在!!";
                return View("~/Views/Shared/AlertMessage.cshtml");
            }

            return View("~/Views/InvoiceNo/VacantNo/DownloadCsv.cshtml", items);

        }

        private void checkInput(InvoiceNoIntervalViewModel viewModel, InvoiceNoInterval? model)
        {
            var table = models.GetTable<InvoiceNoInterval>();

            if (model == null)
            {
                if (!viewModel.TrackID.HasValue)
                {
                    ModelState.AddModelError("TrackID", "字軌未設定!!");
                }

                if (!viewModel.SellerID.HasValue)
                {
                    ModelState.AddModelError("SellerID", "營業人錯誤!!");
                }

            }

            if (!viewModel.StartNo.HasValue || !(viewModel.StartNo >= 0 && viewModel.StartNo < 100000000))
            {
                ModelState.AddModelError("StartNo", "起號非8位整數!!");
            }
            else if (!viewModel.EndNo.HasValue || !(viewModel.EndNo >= 0 && viewModel.EndNo < 100000000))
            {
                ModelState.AddModelError("EndNo", "迄號非8位整數!!");
            }
            else if (viewModel.EndNo <= viewModel.StartNo || ((viewModel.EndNo - viewModel.StartNo + 1) % 50 != 0))
            {
                ModelState.AddModelError("StartNo", "不符號碼大小順序與差距為50之倍數原則!!");
            }
            else
            {
                if (model != null)
                {
                    if (model.InvoiceNoAssignment.Count > 0)
                    {
                        ModelState.AddModelError("IntervalID", "該區間之號碼已經被使用,不可修改!!!!");
                    }
                    //else if (table.Any(t => t.IntervalID != model.IntervalID && t.TrackID == model.TrackID && t.StartNo >= viewModel.EndNo && t.InvoiceNoAssignments.Count > 0
                    //    && t.SellerID == model.SellerID))
                    //{
                    //    ModelState.AddModelError("StartNo", "違反序時序號原則該區段無法修改!!");
                    //}
                    else if (table.Any(t => t.IntervalID != model.IntervalID && t.TrackID == model.TrackID
                        && ((t.EndNo <= viewModel.EndNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.StartNo >= viewModel.StartNo) || (t.StartNo <= viewModel.StartNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.EndNo >= viewModel.EndNo))))
                    {
                        var appliedItem = table
                                .Where(t => t.TrackID == model.TrackID
                                    && ((t.EndNo <= viewModel.EndNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.StartNo >= viewModel.StartNo) || (t.StartNo <= viewModel.StartNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.EndNo >= viewModel.EndNo)))
                                .First();
                        ModelState.AddModelError("StartNo", $"本區段營業人({appliedItem.InvoiceTrackCodeAssignment.Seller.ReceiptNo})已使用!!");
                        //ModelState.AddModelError("StartNo", "系統中已存在重疊的區段!!");
                    }
                }
                else
                {
                    //if (table.Any(t => t.TrackID == viewModel.TrackID && t.StartNo >= viewModel.EndNo && t.InvoiceNoAssignments.Count > 0
                    //    && t.SellerID == viewModel.SellerID))
                    //{
                    //    ModelState.AddModelError("StartNo", "違反序時序號原則該區段無法新增!!");
                    //}
                    //else 
                    if (table.Any(t => t.TrackID == viewModel.TrackID
                        && ((t.EndNo <= viewModel.EndNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.StartNo >= viewModel.StartNo) || (t.StartNo <= viewModel.StartNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.EndNo >= viewModel.EndNo))))
                    {
                        var appliedItem = table
                                .Where(t => t.TrackID == viewModel.TrackID
                                    && ((t.EndNo <= viewModel.EndNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.StartNo >= viewModel.StartNo) || (t.StartNo <= viewModel.StartNo && t.EndNo >= viewModel.StartNo) || (t.StartNo <= viewModel.EndNo && t.EndNo >= viewModel.EndNo)))
                                .First();
                        ModelState.AddModelError("StartNo", $"本區段營業人({appliedItem.InvoiceTrackCodeAssignment.Seller.ReceiptNo})已使用!!");
                    }
                }
            }
        }

        public ActionResult LockInterval([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval model = result.Model as InvoiceNoInterval;
            if (model == null)
            {
                return result;
            }

            model.LockID = viewModel.LockID;
            models.SubmitChanges();

            return View("~/Views/InvoiceNo/Module/DataItem.cshtml", model);

        }

        public ActionResult CommitItem([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval model = result.Model as InvoiceNoInterval;

            checkInput(viewModel, model);

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = ModelState;
                if (model != null)
                    ViewBag.DataRole = "edit";
                else
                    ViewBag.DataRole = "add";
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            if (model == null)
            {
                var codeAssignment = models.GetTable<InvoiceTrackCodeAssignment>().Where(t => t.SellerID == viewModel.SellerID && t.TrackID == viewModel.TrackID).FirstOrDefault();
                if (codeAssignment == null)
                {
                    codeAssignment = new InvoiceTrackCodeAssignment
                    {
                        SellerID = viewModel.SellerID.Value,
                        TrackID = viewModel.TrackID.Value
                    };

                    models.GetTable<InvoiceTrackCodeAssignment>().Add(codeAssignment);
                }

                model = new InvoiceNoInterval { };
                codeAssignment.InvoiceNoInterval.Add(model);
            }

            model.StartNo = viewModel.StartNo.Value;
            model.EndNo = viewModel.EndNo.Value;

            models.SubmitChanges();

            viewModel.DeviceName = viewModel.DeviceName.GetEfficientString();
            if(viewModel.DeviceName == null)
            {
                models.ExecuteCommand("delete InvoiceNoSegment where SegmentID = {0}", model.IntervalID);
            }
            else
            {
                var deviceItem = model.InvoiceNoSegment
                    ?? (model.InvoiceNoSegment =
                        new InvoiceNoSegment
                        {
                        });
                deviceItem.DeviceName = viewModel.DeviceName;
                models.SubmitChanges();
            }

            // 新增時 InvoiceTrackCodeAssignment / InvoiceNoInterval 為 new 出來的實體(非 Lazy Loading Proxy)，
            // Seller、Track 等導覽屬性不會自動載入；以 Include 重新查詢，EF 會補齊已追蹤實體的導覽屬性。
            var intervalID = model.IntervalID;
            model = models.GetTable<InvoiceNoInterval>()
                .Include(i => i.InvoiceTrackCodeAssignment).ThenInclude(a => a.Seller).ThenInclude(s => s.POSDevice)
                .Include(i => i.InvoiceTrackCodeAssignment).ThenInclude(a => a.Seller).ThenInclude(s => s.MasterOrganization)
                .Include(i => i.InvoiceTrackCodeAssignment).ThenInclude(a => a.Track)
                .Include(i => i.InvoiceTrackCodeAssignment).ThenInclude(a => a.InvoiceNoMainAssignment)
                .Include(i => i.InvoiceNoSegment)
                .Include(i => i.InvoiceNoAssignment)
                .Include(i => i.InvoiceNoAllocation)
                .AsSplitQuery()
                .First(i => i.IntervalID == intervalID);

            return View("~/Views/InvoiceNo/Module/DataItem.cshtml", model);

        }

        public ActionResult ApplyHeadquarter([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval? model = result.Model as InvoiceNoInterval;

            if (model == null)
            {
                return result;
            }

            var mainAssignment = model.InvoiceTrackCodeAssignment.InvoiceNoMainAssignment
                .Where(t => (t.StartNo <= model.StartNo && t.EndNo >= model.StartNo)
                        || (t.StartNo <= model.EndNo && t.EndNo >= model.EndNo))
                .FirstOrDefault();

            if (mainAssignment == null)
            {
                model.InvoiceTrackCodeAssignment.InvoiceNoMainAssignment.Add(new InvoiceNoMainAssignment
                {
                    StartNo = model.StartNo,
                    EndNo = model.EndNo,
                });

                models!.SubmitChanges();
            }

            return View("~/Views/InvoiceNo/Module/DataItem.cshtml", model);

        }

        public ActionResult ApplyBranch([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)ApplyHeadquarter(viewModel);
            InvoiceNoInterval? model = result.Model as InvoiceNoInterval;

            if (model == null)
            {
                return result;
            }

            return View("~/Views/InvoiceNo/Module/ApplyBranch.cshtml", model);

        }

        public ActionResult CommitBranch([FromJsonOrForm]InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval? model = result.Model as InvoiceNoInterval;

            if (model == null)
            {
                return result;
            }

            var masterAssignment = model.InvoiceTrackCodeAssignment.InvoiceNoMainAssignment
                .Where(t => t.StartNo <= model.StartNo && t.EndNo >= model.StartNo
                        && t.StartNo <= model.EndNo && t.EndNo >= model.EndNo)
                .FirstOrDefault();

            if(masterAssignment == null)
            {
                return Json(new { result = false, message = "請先設定總公司之號碼區間!!" });
            }

            if (!viewModel.SellerID.HasValue)
            {
                ModelState.AddModelError("SellerID", "營業人錯誤!!");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            InvoiceTrackCodeAssignment? trackCodeAssignment = 
                models!.GetTable<InvoiceTrackCodeAssignment>()
                    .Where(t => t.SellerID == viewModel.SellerID && t.TrackID == model.TrackID)
                    .FirstOrDefault();

            if (trackCodeAssignment == null)
            {
                trackCodeAssignment = new InvoiceTrackCodeAssignment
                {
                    SellerID = viewModel.SellerID!.Value,
                    TrackID = model.TrackID
                };

                masterAssignment.InvoiceTrackCodeAssignmentNavigation.Add(trackCodeAssignment);
                models!.SubmitChanges();
            }


            //models.ExecuteCommand(@"UPDATE InvoiceNoInterval
            //    SET     SellerID = {0}
            //    WHERE   (IntervalID = {1})", viewModel.SellerID!, model.IntervalID);
            model.InvoiceTrackCodeAssignment = trackCodeAssignment;
            models!.SubmitChanges();

            return View("~/Views/InvoiceNo/Module/DataItem.cshtml", model);

        }

        public ActionResult EditNoInterval([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            if (viewModel.KeyID != null)
            {
                viewModel.IntervalID = viewModel.DecryptKeyValue();
            }

            var item = models.GetTable<InvoiceNoInterval>()
                .Where(d => d.IntervalID == viewModel.IntervalID)
                .FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "配號區間資料錯誤!!");
            }

            var profile = HttpContext.GetUser();
            if (!profile.IsSystemAdmin())
            {
                if (item.InvoiceTrackCodeAssignment.SellerID != profile.CurrentUserRole.OrganizationCategory.CompanyID
                        && !models.GetTable<InvoiceIssuerAgent>().Any(a => a.IssuerID == item.InvoiceTrackCodeAssignment.SellerID && a.AgentID == profile.CurrentUserRole.OrganizationCategory.CompanyID))
                    return View("~/Views/Shared/AlertMessage.cshtml", model: "配號區間資料錯誤!!");
            }

            return View("~/Views/InvoiceNo/Module/EditItem.cshtml", item);

        }

        public ActionResult DeleteNoInterval([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item == null)
                return result;

            try
            {

                models.ExecuteCommand("delete InvoiceNoInterval where IntervalID = {0}", item.IntervalID);
                return Json(new { result = true });
            } 
            catch(Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }

        }

        public ActionResult SplitNoInterval([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item == null)
                return result;

            try
            {
                var currentNo = item.CurrentAllocatingNo();
                var remained = item.EndNo - currentNo + 1;
                if (remained > 100)
                {
                    var cutpoint = item.EndNo - ((remained - 100) / 50 * 50);
                    if (cutpoint == item.EndNo)
                    {
                        return Json(new { result = false, message = "剩餘號碼不足單一本組數，無法分割！" });
                    }

                    InvoiceNoInterval newItem = new InvoiceNoInterval
                    {
                        EndNo = item.EndNo,
                        SellerID = item.SellerID,
                        TrackID = item.TrackID,
                        StartNo = cutpoint + 1,
                    };
                    models.GetTable<InvoiceNoInterval>().Add(newItem);
                    item.EndNo = cutpoint;
                    models.SubmitChanges();

                    return Json(new { result = true });

                }
                return Json(new { result = false });
            }
            catch (Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }

        }

        public ActionResult CommitAllotment([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item == null)
                return result;

            if(!viewModel.Parts.HasValue || viewModel.Parts<=0)
            {
                ModelState.AddModelError("Parts", "請輸入均分本數!!");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            int interval = viewModel.Parts.Value * 50;
            int startNo = item.StartNo + interval;
            int endNo = item.EndNo + 1;
            int intervalEndNo;
            item.EndNo = startNo - 1;

            var intervals = models.GetTable<InvoiceNoInterval>();

            while (startNo < endNo)
            {
                intervalEndNo = Math.Min(startNo + interval, endNo);
                intervals.Add(new InvoiceNoInterval
                {
                    TrackID = item.TrackID,
                    SellerID = item.SellerID,
                    StartNo = startNo,
                    EndNo = intervalEndNo - 1,
                });
                startNo = intervalEndNo;
            }

            models.SubmitChanges();
            return Json(new { result = true });

        }

        public ActionResult AllotInterval([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item != null)
            {
                result.ViewName = "~/Views/InvoiceNo/Module/AllotInterval.cshtml";
            }
            return result;
        }

        public ActionResult SplitBooklets([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item != null)
            {
                result.ViewName = "~/Views/InvoiceNo/Module/SplitBooklets.cshtml";
            }
            return result;
        }

        public ActionResult CommitSplitBooklets([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item == null)
                return result;

            if (item.InvoiceNoAssignment.Any() || item.InvoiceNoAllocation.Any())
            {
                return Json(new { result = false, message = "配號區間已開始使用，無法分割本組數！" });
            }

            int booklets = (item.EndNo - item.StartNo + 1) / 50;

            if (viewModel.SplitMode != 0 && viewModel.SplitMode != 1)
            {
                ModelState.AddModelError("SplitMode", "請選擇保留本數或分割本數!!");
            }

            if (!viewModel.Parts.HasValue)
            {
                ModelState.AddModelError("Parts", "請輸入本數!!");
            }
            else if (viewModel.Parts <= 0 || viewModel.Parts >= booklets)
            {
                ModelState.AddModelError("Parts", $"本數必須大於0且小於本組數({booklets})!!");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            // 保留本數：原區段保留輸入本數；分割本數：原區段保留其餘本數。新區段一律接在原區段之後。
            int keepBooklets = viewModel.SplitMode == 0 ? viewModel.Parts!.Value : booklets - viewModel.Parts!.Value;
            int cutpoint = item.StartNo + keepBooklets * 50 - 1;

            models.GetTable<InvoiceNoInterval>().Add(new InvoiceNoInterval
            {
                TrackID = item.TrackID,
                SellerID = item.SellerID,
                StartNo = cutpoint + 1,
                EndNo = item.EndNo,
            });
            item.EndNo = cutpoint;

            models.SubmitChanges();
            return Json(new { result = true });
        }


        public ActionResult IntervalItem([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewResult result = (ViewResult)EditNoInterval(viewModel);
            InvoiceNoInterval item = result.Model as InvoiceNoInterval;

            if (item == null)
                return result;

            return View("~/Views/InvoiceNo/Module/DataItem.cshtml", item);
        }

        public ActionResult TrackCodeSelector([FromJsonOrForm] InquireNoIntervalViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            return View("~/Views/InvoiceNo/Module/TrackCodeSelector.cshtml");
        }

        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult VacantNoIndex()
        {
            return View("~/Views/InvoiceNo/VacantNoIndex.cshtml");
        }

        public ActionResult ProcessVacantNo(InquireNoIntervalViewModel viewModel)
        {
            var profile = HttpContext.GetUser();

            ViewBag.ViewModel = viewModel;

            if (!viewModel.SellerID.HasValue)
            {
                ModelState.AddModelError("SellerID", "請選擇開立人!!");
            }

            if (!viewModel.Year.HasValue)
            {
                ModelState.AddModelError("Year", "請選擇年份!!");
            }

            if (!viewModel.PeriodNo.HasValue)
            {
                ModelState.AddModelError("PeriodNo", "請選擇期別!!");
            }

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            viewModel.Push($"{viewModel.SellerID}-{viewModel.Year}{viewModel.PeriodNo:00}.json");

            //TrackNoIntervalManager manager = new TrackNoIntervalManager(models);
            //manager.SettleUnassignedInvoiceNOPeriodically(viewModel.Year.Value, viewModel.PeriodNo.Value, viewModel.SellerID);

            ViewBag.Message = "重新整理進行中，請稍後再次查詢!!";
            return View("~/Views/Shared/AlertMessage.cshtml");


        }

        public ActionResult EditPOSBooklets([FromJsonOrForm] InvoiceNoIntervalViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            var item = models.GetTable<InvoiceNoInterval>().Where(i => i.IntervalID == viewModel.IntervalID).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "配號區間資料錯誤!!");
            }

            return View("~/Views/InvoiceNo/Module/EditPOSBooklets.cshtml", item);
        }

        public ActionResult UploadInvoiceTrackCode(InvoiceViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            return View("~/Views/InvoiceNo/UploadInvoiceTrackCode.cshtml");
        }


        public ActionResult UploadToPreview(IEnumerable<IFormFile> excelFile)
        {
            if (excelFile == null || excelFile.Count() < 1)
            {
                return Json(new { result = false, message = "未選取檔案或檔案上傳失敗" });
            }

            if (excelFile.Count() != 1)
            {
                return Json(new { result = false, message = "請上傳單一檔案" });
            }

            try
            {
                var file = excelFile.First();
                String fileName = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, $"{DateTime.Now.Ticks}_{Path.GetFileName(file.FileName)}");
                file.SaveAs(fileName);

                List<UploadInvoiceTrackCodeModel> items;
                using (var ds = fileName.ImportExcelByClosedXML())
                {
                    if (ds.Tables.Count == 0)
                    {
                        return Json(new { result = false, message = "Excel檔未包含工作表" });
                    }

                    items = new List<UploadInvoiceTrackCodeModel>();
                    foreach(DataRow r in ds.Tables[0].Rows)
                    {
                        UploadInvoiceTrackCodeModel item = new UploadInvoiceTrackCodeModel { };
                        try
                        {
                            item.ReceiptNo = r.GetString((int)UploadInvoiceTrackField.營業人統編).GetEfficientString();
                            item.TrackCode = r.GetString((int)UploadInvoiceTrackField.字軌).GetEfficientString();
                            item.Year = r.GetData<short>((int)UploadInvoiceTrackField.年份);
                            item.PeriodNo = r.GetData<int>((int)UploadInvoiceTrackField.發票期別);
                            item.StartNo = r.GetData<int>((int)UploadInvoiceTrackField.發票起號);
                            item.EndNo = r.GetData<int>((int)UploadInvoiceTrackField.發票迄號);
                        }
                        catch (Exception ex)
                        {
                            item.Message = ex.Message;
                        }
                        items.Add(item);
                    }
                }

                ValidateUploadData(items);

                return View("~/Views/InvoiceNo/Module/PreviewInvoiceTrackCode.cshtml", items);

            }
            catch (Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }
        }

        private void ValidateUploadData(List<UploadInvoiceTrackCodeModel> items)
        {
            var profile = HttpContext.GetUser();

            foreach (var viewModel in items.Where(i => i.Message == null))
            {
                ModelState.Clear();

                if (!profile.IsSystemAdmin())
                {
                    viewModel.SellerID = models.GetTable<InvoiceIssuerAgent>().Where(a => a.AgentID == profile.CurrentUserRole.OrganizationCategory.CompanyID
                                    && a.Issuer.ReceiptNo == viewModel.ReceiptNo).FirstOrDefault()?.IssuerID;
                }
                else
                {
                    viewModel.SellerID = models.GetTable<Organization>().Where(o => o.ReceiptNo == viewModel.ReceiptNo).FirstOrDefault()?.CompanyID;
                }

                var year = viewModel.Year + 1911;
                viewModel.TrackID = models.GetTable<InvoiceTrackCode>().Where(t => t.Year == year && t.PeriodNo == viewModel.PeriodNo && t.TrackCode == viewModel.TrackCode)
                        .FirstOrDefault()?.TrackID;

                checkInput(viewModel, null);

                if (!ModelState.IsValid)
                {
                    viewModel.Message = ModelState.ErrorMessage();
                }
            }
        }

        public ActionResult UploadToPreviewE0501(IFormFile theFile)
        {
            if (!(theFile?.Length > 0))
            {
                return Json(new { result = false, message = "未選取檔案或檔案上傳失敗" });
            }

            try
            {
                var file = theFile;
                String fileName = Path.Combine(Logger.LogDailyPath, $"{DateTime.Now.Ticks}_{Path.GetFileName(file.FileName)}");
                file.SaveAs(fileName);

                List<UploadInvoiceTrackCodeModel> items= new List<UploadInvoiceTrackCodeModel>();
                XmlDocument doc = new XmlDocument();
                doc.Load(fileName);

                if (doc.DocumentElement?["InvoicePack"]?["InvoiceAssignNo"] != null)
                {
                    foreach (XmlElement data in doc.DocumentElement["InvoicePack"]!.GetElementsByTagName("InvoiceAssignNo"))
                    {
                        UploadInvoiceTrackCodeModel item = new UploadInvoiceTrackCodeModel { };
                        try
                        {
                            item.ReceiptNo = data["Ban"].InnerText;
                            item.TrackCode = data["InvoiceTrack"].InnerText;
                            int yearNo = int.Parse(data["YearMonth"].InnerText);
                            item.Year = (short)(yearNo/100);
                            item.PeriodNo = (yearNo % 10) / 2;
                            item.StartNo = int.Parse(data["InvoiceBeginNo"].InnerText);
                            item.EndNo = int.Parse(data["InvoiceEndNo"].InnerText);
                        }
                        catch (Exception ex)
                        {
                            item.Message = ex.Message;
                        }
                        items.Add(item);
                    }
                }

                ValidateUploadData(items);

                return View("~/Views/InvoiceNo/Module/PreviewInvoiceTrackCode.cshtml", items);

            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }
        }

        static class MOF_InvoiceTrackNoField
        {
            public const int 營業人統編 = 0;
            public const int 發票類別代號 = 1;
            public const int 發票類別 = 2;
            public const int 發票期別 = 3;
            public const int 發票字軌名稱 = 4;
            public const int 發票起號 = 5;
            public const int 發票迄號 = 6;
        }

        public ActionResult UploadToPreviewMOF(IFormFile theFile)
        {
            if (theFile == null)
            {
                return Json(new { result = false, message = "未選取檔案或檔案上傳失敗" });
            }

            try
            {
                String fileName = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, $"{DateTime.Now.Ticks}_{Path.GetFileName(theFile.FileName)}");
                theFile.SaveAs(fileName);

                List<UploadInvoiceTrackCodeModel> items = new List<UploadInvoiceTrackCodeModel>();

                using (StreamReader sr = new StreamReader(fileName))
                {
                    var line = sr.ReadLine();
                    String[] column;
                    Regex checkYear = new Regex("([0-9]+)/([0-9]+)~([0-9]+)/([0-9]+)");
                    while ((column = sr.ReadLine()?.ParseCsv()) != null)
                    {
                        if (column.Length > MOF_InvoiceTrackNoField.發票迄號)
                        {
                            UploadInvoiceTrackCodeModel item = new UploadInvoiceTrackCodeModel { };
                            try
                            {
                                item.ReceiptNo = column[MOF_InvoiceTrackNoField.營業人統編].GetEfficientString();
                                item.TrackCode = column[MOF_InvoiceTrackNoField.發票字軌名稱].GetEfficientString();
                                var match = checkYear.Match(column[MOF_InvoiceTrackNoField.發票期別].GetEfficientString());
                                short year;
                                int monthStart;
                                int monthEnd;
                                if (match != null && match.Groups.Count == 5
                                    && match.Groups[1].Value == match.Groups[3].Value
                                    && short.TryParse(match.Groups[1].Value, out year)
                                    && int.TryParse(match.Groups[2].Value, out monthStart)
                                    && int.TryParse(match.Groups[4].Value, out monthEnd)
                                    && monthStart + 1 == monthEnd
                                    && (monthEnd % 2) == 0)
                                {
                                    item.Year = year;
                                    item.PeriodNo = monthEnd / 2;
                                }

                                int startNo, endNo;
                                if (int.TryParse(column[MOF_InvoiceTrackNoField.發票起號].GetEfficientString(), out startNo))
                                {
                                    item.StartNo = startNo;
                                }

                                if (int.TryParse(column[MOF_InvoiceTrackNoField.發票迄號].GetEfficientString(), out endNo))
                                {
                                    item.EndNo = endNo;
                                }
                            }
                            catch (Exception ex)
                            {
                                item.Message = ex.Message;
                            }
                            items.Add(item);
                        }
                    }
                }

                var profile = HttpContext.GetUser();

                foreach (var viewModel in items.Where(i => i.Message == null))
                {
                    ModelState.Clear();

                    if (!profile.IsSystemAdmin())
                    {
                        viewModel.SellerID = models.GetTable<InvoiceIssuerAgent>().Where(a => a.AgentID == profile.CurrentUserRole.OrganizationCategory.CompanyID
                                        && a.Issuer.ReceiptNo == viewModel.ReceiptNo).FirstOrDefault()?.IssuerID;
                    }
                    else
                    {
                        viewModel.SellerID = models.GetTable<Organization>().Where(o => o.ReceiptNo == viewModel.ReceiptNo).FirstOrDefault()?.CompanyID;
                    }

                    var year = viewModel.Year + 1911;
                    viewModel.TrackID = models.GetTable<InvoiceTrackCode>().Where(t => t.Year == year && t.PeriodNo == viewModel.PeriodNo && t.TrackCode==viewModel.TrackCode)
                            .FirstOrDefault()?.TrackID;

                    checkInput(viewModel, null);

                    if (!ModelState.IsValid)
                    {
                        viewModel.Message = ModelState.ErrorMessage();
                    }
                }

                return View("~/Views/InvoiceNo/Module/PreviewInvoiceTrackCode.cshtml", items);

            }
            catch (Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }
        }

        /// <summary>
        /// 上傳發票字軌資料
        /// </summary>
        /// <param name="viewModel"></param>
        /// <returns></returns>
        public ActionResult CommitUpload([FromJsonOrForm] QueryViewModel viewModel)
        {
            // 取畫面資料
            if (viewModel.KeyItems != null && viewModel.KeyItems.Length > 0)
            {
                List<UploadInvoiceTrackCodeModel?> items = viewModel.KeyItems
                    .Select(k => JsonConvert.DeserializeObject<UploadInvoiceTrackCodeModel>(k.DecryptData()))
                    .ToList();

                foreach(var item in items)
                {
                    if(item == null)
                    {
                        continue;
                    }

                    ModelState.Clear();
                    CommitItem(item);
                    if(!ModelState.IsValid)
                    {
                        item.Message = ModelState.ErrorMessage();
                    }
                    else
                    {
                        item.Message = "已匯入成功";
                    }
                }

                return View("~/Views/InvoiceNo/Module/PreviewInvoiceTrackCode.cshtml", items);

            }

            return Json(new { result = false, message = "資料錯誤!!" });

        }

        /// <summary>
        /// 取得上傳發票字軌資料的範例檔
        /// </summary>
        /// <returns></returns>
        public async Task<ActionResult> GetUploadInvoiceTrackCodeSampleAsync()
        {
            //var items = models.GetTable<InvoiceItem>().Where(i => false).Take(100);

            using (DataSet ds = new DataSet())
            {
                DataTable table = new DataTable("發票字軌號碼");
                ds.Tables.Add(table);

                table.Columns.Add(UploadInvoiceTrackField.營業人統編.ToString());
                table.Columns.Add(UploadInvoiceTrackField.年份.ToString());
                table.Columns.Add(UploadInvoiceTrackField.發票期別.ToString());
                table.Columns.Add(UploadInvoiceTrackField.字軌.ToString());
                table.Columns.Add(UploadInvoiceTrackField.發票起號.ToString());
                table.Columns.Add(UploadInvoiceTrackField.發票迄號.ToString());

                DataRow row = table.NewRow();
                row[0] = "42523557";
                row[1] = "109";
                row[2] = "1";
                row[3] = "CY";
                row[4] = "00000001";
                row[5] = "00000100";

                table.Rows.Add(row);

                await ds.SaveAsExcelAsync(Response, String.Format("attachment;filename={0}", HttpUtility.UrlEncode("UploadInvoiceTrackCodeSample.xlsx")));
            }

            return new EmptyResult();
        }

        [HttpPost]
        public ActionResult UploadPreparedE0402()
        {
            try
            {
                ModelExtension.Properties.AppSettings.Default.E0402Outbound.CheckStoredPath();

                if (Request.Form.Files.Count > 0)
                {
                    var files = Request.Form.Files;

                    for (int i = 0; i < files.Count; i++)
                    {
                        var file = files[i];
                        if (file != null && file.Length > 0)
                        {
                            string filePath = Path.Combine(ModelExtension.Properties.AppSettings.Default.E0402Outbound, Path.GetFileName(file.FileName));
                            file.SaveAs(filePath);
                        }
                    }

                    return Json(new { result = true, message = "檔案上傳成功" });
                }
                else
                {
                    return Json(new { result = false, message = "沒有檔案被選取" });
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                return Json(new { success = false, message = "檔案上傳失敗: " + ex.Message });
            }
        }
    }

    public enum UploadInvoiceTrackField
    {
        營業人統編 = 0,
        年份 = 1,
        發票期別 = 2,
        字軌 = 3,
        發票起號 = 4,
        發票迄號 = 5,
    }
}