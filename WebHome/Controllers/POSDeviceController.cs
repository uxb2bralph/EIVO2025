using ClosedXML.Excel;
using WebHome.Infrastructure.Auditing;
using CommonLib.Core.Utility;
using CommonLib.Utility;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ModelCore.DataEntity;
using ModelCore.Helper;
using ModelCore.InvoiceManagement;
using ModelCore.InvoiceManagement.Validator;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using ModelCore.Schema.EIVO;
using ModelCore.Security;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Linq;
using System.Data.SqlClient;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web;
using System.Xml;
using System.Xml.Linq;
using WebHome.Helper;
using WebHome.Models;
using WebHome.Models.ViewModel;


namespace WebHome.Controllers
{
    // POS 設備介接，非 Web UI 操作
    [NoAudit]
    public class POSDeviceController : SampleController<InvoiceItem>
    {
        public POSDeviceController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        // GET: POSDevice
        public async Task<ActionResult> AllocateInvoiceNoAsync()
        {
            POSDeviceViewModel? viewModel = await PrepareViewModelAsync<POSDeviceViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            //if (String.IsNullOrEmpty(Request.ContentType) && String.IsNullOrEmpty(Request.Params["Query_String"]))
            //{
            //    using (StreamReader reader = new StreamReader(Request.InputStream, Request.ContentEncoding))
            //    {
            //        viewModel = JsonConvert.DeserializeObject<POSDeviceViewModel>(reader.ReadToEnd());
            //    }
            //}

            /**
                Http Header
                Seed: RANDOM[16]
                Authorization: Base64(ToHexString(SHA256([Vendor 統編] + [Activation Key] + [Seed])))

                {
	                "SellerID": "[商家統編]",
	                "Booklet": 1
                }
             */

            await Request.SaveAsAsync(System.IO.Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, String.Format("{0}.txt", DateTime.Now.Ticks)), true);

            if (viewModel.Booklet.HasValue)
            {
                viewModel.quantity = viewModel.Booklet * 50;
            }

            viewModel.Seed = Request.Headers["Seed"].FirstOrDefault().GetEfficientString();
            viewModel.Authorization = Request.Headers["Authorization"].FirstOrDefault().GetEfficientString();

            List<InvoiceNoAllocation> items = models!.AllocateInvoiceNo(viewModel);
            var item = items.FirstOrDefault();

            return Json(new
            {
                viewModel.SellerID,
                item?.Interval.InvoiceTrackCodeAssignment.Track.Year,
                item?.Interval.InvoiceTrackCodeAssignment.Track.PeriodNo,
                invoice_issue = items.Select(t => new
                {
                    sn = t.Interval.InvoiceTrackCodeAssignment.Track.TrackCode + String.Format("{0:00000000}", t.InvoiceNo),
                    random = t.RandomNo,
                    aesbase64 = t.EncryptedContent
                }).ToArray()
            });
        }

        public async Task<ActionResult> CommitInvoiceAsync()
        {
            InvoiceViewModel? viewModel = await PrepareViewModelAsync<InvoiceViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            int no;
            int.TryParse(viewModel.No, out no);
            var item = models!.GetTable<InvoiceNoAllocation>().Where(i => i.InvoiceNo == no && i.Interval.InvoiceTrackCodeAssignment.Track.TrackCode == viewModel.TrackCode).FirstOrDefault();

            if (item == null)
                return Json(new { result = false, message = "發票號碼錯誤!!" });

            var seller = item.Interval.InvoiceTrackCodeAssignment.Seller;

            viewModel.SellerName = seller.CompanyName;
            viewModel.SellerReceiptNo = seller.ReceiptNo;

            InvoiceViewModelValidator validator = new InvoiceViewModelValidator(new ModelSource(this.DataSource), seller);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return Json(new { result = false, message = exception.Message });
            }

            InvoiceItem newItem = validator.InvoiceItem;
            models.GetTable<InvoiceItem>().Add(newItem);
            item.Status = (int)Naming.UploadStatusDefinition.匯入成功;
            models.SubmitChanges();

            viewModel.TrackCode = newItem.TrackCode;
            viewModel.No = newItem.No;

            return Json(new { result = true });

        }

        public async Task<ActionResult> GetIncompleteInvoiceNoAsync()
        {
            POSDeviceViewModel? viewModel = await PrepareViewModelAsync<POSDeviceViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            List<InvoiceNoAllocation> items = new List<InvoiceNoAllocation>();

            //receiptNo = receiptNo.GetEfficientString();
            var seller = models!.GetTable<Organization>().Where(c => c.ReceiptNo == viewModel.company_id).FirstOrDefault();
            if (seller != null)
            {
                items = models.GetTable<InvoiceNoAllocation>().Where(d => d.Status == (int)Naming.UploadStatusDefinition.等待匯入)
                    .Where(d => d.Interval.InvoiceTrackCodeAssignment.SellerID == seller.CompanyID).ToList();
            }

            return Json(new
            {
                invoice_pending = items.Select(t => new
                {
                    sn = t.Interval.InvoiceTrackCodeAssignment.Track.TrackCode + String.Format("{0:00000000}", t.InvoiceNo),
                    time = String.Format("{0:yyyy/MM/dd HH:mm:ss}", t.AllocateDate)
                }).ToArray()
            });
        }

        public ActionResult VerifyAllowance()
        {
            XmlDocument viewModel = new XmlDocument();
            if (Request.ContentLength > 0)
            {
                Request.Body.Position = 0;
                viewModel.Load(Request.Body);
            }
            ViewBag.ViewModel = viewModel;
            return View("~/Views/POSDevice/VerifyAllowance.cshtml");
        }

        public ActionResult UploadAttachment()
        {

            return Json(new { result = true });
        }

        public ActionResult InspectInvoice([FromJsonOrForm] POSDeviceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            if (viewModel.Seed == null)
            {
                viewModel.Seed = Request.Headers["Seed"].ToString().GetEfficientString();
            }
            if (viewModel.Authorization == null)
            {
                viewModel.Authorization = Request.Headers["Authorization"].ToString().GetEfficientString();
            }

            InvoiceItem? item = null;
            var receiptNo = viewModel.company_id.GetEfficientString();
            var orgItems = models!.GetTable<Organization>().Where(c => c.ReceiptNo == receiptNo);
            var seller = orgItems.FirstOrDefault();
            if (seller != null)
            {
                bool auth = models.CheckAuthToken(seller, viewModel) != null;
                if (auth)
                {
                    viewModel.InvoiceNo = viewModel.InvoiceNo.GetEfficientString();
                    var match = viewModel.InvoiceNo.ParseInvoiceNo();

                    if (match.Success)
                    {
                        var issuers = models.GetTable<InvoiceIssuerAgent>().Where(c => c.AgentID == seller.CompanyID);
                        item = models.GetTable<InvoiceItem>()
                                .Where(i => i.TrackCode == match.Groups[1].Value && i.No == match.Groups[2].Value)
                                .Where(i => i.SellerID == seller.CompanyID || issuers.Any(a => a.IssuerID == i.SellerID))
                                .OrderByDescending(i => i.InvoiceID)
                                .FirstOrDefault();

                    }
                }
            }

            return View("~/Views/POSDevice/InspectInvoice.cshtml", item);

        }

        public async Task<ActionResult> InspectAllowanceAsync()
        {
            POSDeviceViewModel? viewModel = await PrepareViewModelAsync<POSDeviceViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            ViewBag.ViewModel = viewModel;
            if (viewModel.Seed == null)
            {
                viewModel.Seed = Request.Headers["Seed"].ToString().GetEfficientString();
            }
            if (viewModel.Authorization == null)
            {
                viewModel.Authorization = Request.Headers["Authorization"].ToString().GetEfficientString();
            }

            InvoiceAllowance? item = null;
            var receiptNo = viewModel.company_id.GetEfficientString();
            var orgItems = models!.GetTable<Organization>().Where(c => c.ReceiptNo == receiptNo);
            var seller = orgItems.FirstOrDefault();
            if (seller != null)
            {
                bool auth = models.CheckAuthToken(seller, viewModel) != null;
                if (auth)
                {
                    viewModel.AllowanceNo = viewModel.AllowanceNo.GetEfficientString();

                    var issuers = models.GetTable<InvoiceIssuerAgent>().Where(c => c.AgentID == seller.CompanyID);
                    item = models.GetTable<InvoiceAllowance>()
                        .Where(i => i.AllowanceNumber == viewModel.AllowanceNo)
                        .Where(i => i.InvoiceAllowanceSeller.SellerID == seller.CompanyID || issuers.Any(a => a.IssuerID == i.InvoiceAllowanceSeller.SellerID))
                        .OrderByDescending(a => a.AllowanceID)
                        .FirstOrDefault();
                }
            }

            return View("~/Views/DataView/D0401.cshtml", item);

        }

    }
}