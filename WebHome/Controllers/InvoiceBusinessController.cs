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
using Microsoft.AspNetCore.Mvc;



using ClosedXML.Excel;
using CommonLib.Core.DataWork;
using WebHome.Helper;
using WebHome.Models;
using WebHome.Models.ViewModel;
using ModelCore.Models.ViewModel;
using ModelCore.DataEntity;
using ModelCore.InvoiceManagement;
using ModelCore.Locale;
using ModelCore.Helper;
using ModelCore.Resource;
using ModelCore.Schema.EIVO;

using CommonLib.Utility;
using ModelCore.InvoiceManagement.InvoiceProcess;
using WebHome.Helper.Security.Authorization;
using System.Threading.Tasks;
using ModelCore.DataEntityWrapper;
using Newtonsoft.Json;

namespace WebHome.Controllers
{
    public class InvoiceBusinessController : SampleController<InvoiceItem>
    {
        public InvoiceBusinessController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        // GET: InvoiceBusiness
        public ActionResult ApplyPOSDevice([FromJsonOrForm] int? id)
        {
            var item = models.GetTable<Organization>().Where(o => o.CompanyID == id).FirstOrDefault();
            if (item == null)
                return Content("營業人資料錯誤!!");

            return View("~/Views/InvoiceBusiness/POSDevice/POSDeviceList.cshtml", item);
        }

        public ActionResult CommitPOS(int? id, int? deviceID, String POSNo)
        {
            var orgItem = models.GetTable<Organization>().Where(o => o.CompanyID == id).FirstOrDefault();
            if (orgItem == null)
                return View("~/Views/Shared/AlertMessage.cshtml", model: "營業人資料錯誤!!");

            POSNo = POSNo.GetEfficientString();
            if (POSNo == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "POS機編號錯誤!!");
            }

            if (orgItem.POSDevice.Any(p => p.POSNo == POSNo && p.DeviceID != deviceID))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "已存在相同的POS機編號!!");
            }

            var item = models.GetTable<POSDevice>().Where(p => p.CompanyID == id && p.DeviceID == deviceID).FirstOrDefault();
            if (item == null)
            {
                item = new POSDevice
                {
                    CompanyID = orgItem.CompanyID
                };
                orgItem.POSDevice.Add(item);
            }
            item.POSNo = POSNo;

            models.SubmitChanges();

            return View("~/Views/InvoiceBusiness/POSDevice/DataItem.cshtml", item);

        }

        public ActionResult DeletePOS(int? id, int deviceID)
        {
            var item = models.DeleteAny<POSDevice>(d => d.CompanyID == id && d.DeviceID == deviceID);

            if (item == null)
            {
                return Json(new { result = false, message = "POS機編號錯誤!!" });
            }

            return Json(new { result = true });

        }

        public ActionResult EditPOS(int? id, int deviceID)
        {
            var item = models.GetTable<POSDevice>().Where(d => d.CompanyID == id && d.DeviceID == deviceID).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "POS機編號錯誤!!");
            }

            return View("~/Views/InvoiceBusiness/POSDevice/EditItem.cshtml", item);

        }

        public ActionResult DataItem(int? id, int deviceID)
        {
            var item = models.GetTable<POSDevice>().Where(d => d.CompanyID == id && d.DeviceID == deviceID).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "POS機編號錯誤!!");
            }

            return View("~/Views/InvoiceBusiness/POSDevice/DataItem.cshtml", item);
        }

        public ActionResult GenerateGUID()
        {
            return Content(Guid.NewGuid().ToString());
        }

        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult CreateInvoice(InvoiceViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            return View("~/Views/InvoiceBusiness/CreateInvoice.cshtml");
        }

        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult EditInvoice([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            int? invoiceID = viewModel.DocID;
            if (!String.IsNullOrEmpty(viewModel.KeyID))
            {
                invoiceID = viewModel.DecryptKeyValue();
            }

            var item = models!.GetTable<InvoiceItem>().Where(i => i.InvoiceID == invoiceID).FirstOrDefault();
            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "查無發票資料!!");
            }

            if (!CanModifyInvoice(HttpContext.GetUser(), item))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "無權限修改此發票!!");
            }

            InvoiceViewModel editModel = BuildInvoiceViewModel(item);
            editModel.KeyID = item.InvoiceID.EncryptKey();  // 保留原發票識別，供 CommitEditInvoice 還原原發票

            ViewBag.ViewModel = editModel;
            ViewBag.CommitAction = "CommitEditInvoice";
            return View("~/Views/InvoiceBusiness/CreateInvoice.cshtml");
        }

        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult CommitEditInvoice([FromJsonOrForm] InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (String.IsNullOrEmpty(viewModel.KeyID))
            {
                return Json(new { result = false, message = "發票資料錯誤!!" });
            }

            int originalID;
            try
            {
                originalID = viewModel.DecryptKeyValue();
            }
            catch
            {
                return Json(new { result = false, message = "發票資料錯誤!!" });
            }

            var original = models!.GetTable<InvoiceItem>().Where(i => i.InvoiceID == originalID).FirstOrDefault();
            if (original == null)
            {
                return Json(new { result = false, message = "查無原發票資料!!" });
            }

            if (!CanModifyInvoice(HttpContext.GetUser(), original))
            {
                return Json(new { result = false, message = "無權限修改此發票!!" });
            }

            var seller = models.GetTable<Organization>().Where(o => o.CompanyID == original.SellerID).FirstOrDefault();
            if (seller == null)
            {
                return Json(new { result = false, message = "發票開立人錯誤!!" });
            }

            viewModel.SellerID = seller.CompanyID;
            viewModel.SellerName = seller.CompanyName;
            viewModel.SellerReceiptNo = seller.ReceiptNo;

            // 沿用原發票號碼，避免驗證器另配新號（TrackCode/No 皆有值時不會呼叫 TrackNoManager）
            viewModel.TrackCode = original.TrackCode;
            viewModel.No = original.No;
            viewModel.InvoiceDate = viewModel.InvoiceDate ?? original.InvoiceDate;

            InvoiceViewModelValidator validator = new InvoiceViewModelValidator(new ModelSource(this.DataSource), seller);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return Json(new { result = false, message = exception.Message });
            }

            // 原發票的號碼配置（若存在則轉移到新發票）
            var assignment = models.GetTable<InvoiceNoAssignment>()
                .Where(a => a.InvoiceID == originalID)
                .Select(a => new { a.IntervalID, a.InvoiceNo })
                .FirstOrDefault();

            var tran = models.EnterTransaction();
            try
            {
                // 1. 建立新發票（沿用原號），取得新的 InvoiceID
                InvoiceItem newItem = validator.InvoiceItem!;
                newItem.CDS_Document.ProcessType = (int?)viewModel.InvoiceProcessType;
                if (original.Track != null)
                {
                    newItem.TrackID = original.TrackID;
                    original.Track = null;
                    models.SubmitChanges();
                }

                models!.GetTable<InvoiceItem>().Add(newItem);
                // 移至 TurnkeyLogFeedback 確認 F0701 已完成後再送出 F0401，避免 F0701 與 F0401 交錯
                //newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.已開立, Naming.InvoiceProcessType.F0401);
                models.SubmitInvoiceChanges();

                // 2. 作廢原發票：ProcessVoidInvoiceRequest + 產出 F0701 至 F0701Outbound（於加星號前，確保作廢號碼正確）
                ModelExtension.Properties.AppSettings.Default.F0701Outbound.CheckStoredPath();
                models.ProcessVoidInvoiceRequest(Naming.VoidActionMode.註銷重開, null, original);
                original.CreateF0701().Save(System.IO.Path.Combine(
                    ModelExtension.Properties.AppSettings.Default.F0701Outbound,
                    "F0701_" + original.TrackCode + original.No + ".xml"));

                //// 3. 號碼配置轉移：先刪除原發票的 InvoiceNoAssignment（DeleteAny 立即送出，避免與唯一索引衝突），再以新 InvoiceID 重建一筆
                //if (assignment != null)
                //{
                //    models.DeleteAny<InvoiceNoAssignment>(a => a.InvoiceID == originalID);
                //    models.GetTable<InvoiceNoAssignment>().Add(new InvoiceNoAssignment
                //    {
                //        InvoiceID = newItem.InvoiceID,
                //        IntervalID = assignment.IntervalID,
                //        InvoiceNo = assignment.InvoiceNo,
                //    });
                //    models.SubmitChanges();
                //}

                // 4. 原發票號結尾加星號，標記為已被取代；
                //    待 Turnkey 回覆 F0701 成功後以 ArchiveInvoice 封存並自 DB 刪除（CommitToClearInvoice）
                original.No = original.No + "*";
                models.SubmitChanges();

                tran.Commit();

                viewModel.TrackCode = newItem.TrackCode;
                viewModel.No = newItem.No;
                return View("~/Views/InvoiceBusiness/Module/InvoiceCreated.cshtml", newItem);
            }
            catch (Exception ex)
            {
                tran.Rollback();
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }
        }

        /// <summary>
        /// 註銷發票(InquireToVoid)查詢結果「修改發票內容」：回傳編輯發票對話框，欄位沿用線上開立發票(CreateInvoice)。
        /// </summary>
        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult ReviseInvoiceDialog([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            int? invoiceID = viewModel.DocID;
            if (!String.IsNullOrEmpty(viewModel.KeyID))
            {
                try
                {
                    invoiceID = viewModel.DecryptKeyValue();
                }
                catch
                {
                    return Json(new { result = false, message = "發票資料錯誤!!" });
                }
            }

            var item = models!.GetTable<InvoiceItem>().Where(i => i.InvoiceID == invoiceID).FirstOrDefault();
            String? error = CheckRevisable(item);
            if (error != null)
            {
                return Json(new { result = false, message = error });
            }

            InvoiceViewModel editModel = BuildInvoiceViewModel(item!);
            editModel.KeyID = item!.InvoiceID.EncryptKey();
            editModel.Remark = item.Remark;

            ViewBag.ViewModel = editModel;
            return View("~/Views/InvoiceBusiness/Module/ReviseInvoiceDialog.cshtml", item);
        }

        /// <summary>
        /// 修改發票內容並註銷原發票：以原發票號碼重開一張新發票(F0401)，原發票註銷重開並產出 F0701。
        /// 流程同 TaskCenter <c>InvoiceService/ReviseInvoice</c>：將表單轉為 <see cref="InvoiceRoot"/> 後交由
        /// <see cref="InvoiceManager.ReviseInvoice"/>（<c>InvoiceRootInvoiceValidatorForRevision</c>）處理。
        /// </summary>
        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult ReviseInvoice([FromJsonOrForm] InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            if (String.IsNullOrEmpty(viewModel.KeyID))
            {
                return Json(new { result = false, message = "發票資料錯誤!!" });
            }

            int originalID;
            try
            {
                originalID = viewModel.DecryptKeyValue();
            }
            catch
            {
                return Json(new { result = false, message = "發票資料錯誤!!" });
            }

            var original = models!.GetTable<InvoiceItem>().Where(i => i.InvoiceID == originalID).FirstOrDefault();
            String? error = CheckRevisable(original);
            if (error != null)
            {
                return Json(new { result = false, message = error });
            }

            var seller = models.GetTable<Organization>().Where(o => o.CompanyID == original!.SellerID).FirstOrDefault();
            if (seller == null)
            {
                return Json(new { result = false, message = "發票開立人錯誤!!" });
            }

            String invoiceNo = original!.TrackCode + original.No;
            InvoiceRoot root = BuildReviseInvoiceRoot(viewModel, original, seller);

            var tran = models.EnterTransaction();
            try
            {
                // 與 request 共用 DbContext（GenericDbContext(mgr) 不會 Dispose 共用的 context）
                InvoiceManager manager = new InvoiceManager(models);
                var failure = manager.ReviseInvoice(root, null);

                if (failure.Count > 0)
                {
                    tran.Rollback();
                    return Json(new { result = false, message = String.Join("\r\n", failure.Values.Select(e => e.Message)) });
                }

                tran.Commit();

                var newItem = manager.EventItems?.FirstOrDefault();
                return Json(new
                {
                    result = true,
                    message = $"發票 {invoiceNo} 已修改完成，原發票已註銷!!",
                    keyID = newItem?.InvoiceID.EncryptKey(),
                    invoiceNo,
                });
            }
            catch (Exception ex)
            {
                tran.Rollback();
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }
        }

        /// <summary>檢查發票是否存在、具修改權限且尚未作廢/被取代。可修改時回傳 null。</summary>
        private String? CheckRevisable(InvoiceItem? item)
        {
            if (item == null)
            {
                return "查無發票資料!!";
            }

            if (!CanModifyInvoice(HttpContext.GetUser(), item))
            {
                return "無權限修改此發票!!";
            }

            if (item.No?.EndsWith('*') == true)
            {
                return "此發票已被修改取代，無法再修改!!";
            }

            if (item.InvoiceCancellation != null)
            {
                return "此發票已作廢，無法修改!!";
            }

            return null;
        }

        /// <summary>
        /// 將編輯表單(<see cref="InvoiceViewModel"/>)轉為交換用 <see cref="InvoiceRoot"/>；
        /// 發票號碼、發票日期、開立人固定沿用原發票（修訂驗證器依此找回原發票）。
        /// </summary>
        private static InvoiceRoot BuildReviseInvoiceRoot(InvoiceViewModel viewModel, InvoiceItem original, Organization seller)
        {
            String? buyerId = viewModel.BuyerReceiptNo.GetEfficientString() ?? "0000000000";
            String? npoban = viewModel.NPOBAN.GetEfficientString();
            String? carrierType = viewModel.CarrierType.GetEfficientString();
            String? carrierId1 = viewModel.CarrierId1.GetEfficientString();
            String? carrierId2 = viewModel.CarrierId2.GetEfficientString() ?? carrierId1;
            bool hasCarrier = carrierType != null && carrierId1 != null;
            bool donate = npoban != null;

            byte taxType = viewModel.TaxType ?? (byte)Naming.TaxTypeDefinition.應稅;
            decimal salesAmount = viewModel.SalesAmount ?? 0m;
            DateTime invoiceDate = original.InvoiceDate ?? DateTime.Now;

            var invoice = new InvoiceRootInvoice
            {
                InvoiceNumber = original.TrackCode + original.No,
                InvoiceDate = String.Format("{0:yyyy/MM/dd}", invoiceDate),
                InvoiceTime = String.Format("{0:HH:mm:ss}", invoiceDate),
                SellerId = seller.ReceiptNo,
                BuyerId = buyerId,
                BuyerName = viewModel.BuyerName.GetEfficientString(),
                BuyerMark = viewModel.BuyerMark,
                CustomerID = viewModel.CustomerID.GetEfficientString(),
                InvoiceType = String.Format("{0:00}", viewModel.InvoiceType ?? (byte)Naming.InvoiceTypeDefinition.一般稅額計算之電子發票),
                CustomsClearanceMark = viewModel.CustomsClearanceMark,
                CustomsClearanceMarkSpecified = viewModel.CustomsClearanceMark.HasValue,
                DonateMark = donate ? "1" : "0",
                NPOBAN = npoban,
                CarrierType = hasCarrier ? carrierType : null,
                CarrierId1 = hasCarrier ? carrierId1 : null,
                CarrierId2 = hasCarrier ? carrierId2 : null,
                // 有載具或捐贈即不列印；否則沿用原發票列印註記
                PrintMark = hasCarrier || donate ? "N" : (original.PrintMark.GetEfficientString() ?? "Y"),
                RandomNumber = viewModel.RandomNo.GetEfficientString() ?? original.RandomNo,
                TaxType = taxType,
                TaxRate = viewModel.TaxRate ?? 0m,
                TaxRateSpecified = viewModel.TaxRate.HasValue,
                TaxAmount = viewModel.TaxAmount ?? 0m,
                TotalAmount = viewModel.TotalAmount ?? 0m,
                Currency = "TWD",
                MainRemark = viewModel.Remark.GetEfficientString(),
                Contact = new InvoiceRootInvoiceContact
                {
                    Name = viewModel.BuyerName.GetEfficientString(),
                    Address = viewModel.Address.GetEfficientString(),
                    TEL = viewModel.Phone.GetEfficientString(),
                    Email = viewModel.EMail.GetEfficientString(),
                },
            };

            // 表單僅有單一銷售額，依課稅別歸入應稅/零稅率/免稅銷售額
            switch ((Naming.TaxTypeDefinition)taxType)
            {
                case Naming.TaxTypeDefinition.零稅率:
                    invoice.ZeroTaxSalesAmount = salesAmount;
                    invoice.ZeroTaxSalesAmountSpecified = true;
                    break;
                case Naming.TaxTypeDefinition.免稅:
                    invoice.FreeTaxSalesAmount = salesAmount;
                    invoice.FreeTaxSalesAmountSpecified = true;
                    break;
                default:
                    invoice.SalesAmount = salesAmount;
                    break;
            }

            if (viewModel.DiscountAmount.HasValue)
            {
                invoice.DiscountAmount = viewModel.DiscountAmount.Value;
                invoice.DiscountAmountSpecified = true;
            }

            var details = new List<InvoiceRootInvoiceInvoiceItem>();
            int count = viewModel.Brief?.Length ?? 0;
            short seqNo = 1;
            for (int i = 0; i < count; i++)
            {
                String? brief = viewModel.Brief![i].GetEfficientString();
                if (brief == null)
                {
                    continue;
                }

                decimal piece = viewModel.Piece?.ElementAtOrDefault(i) ?? 0m;
                decimal unitCost = viewModel.UnitCost?.ElementAtOrDefault(i) ?? 0m;
                details.Add(new InvoiceRootInvoiceInvoiceItem
                {
                    Description = brief,
                    Item = viewModel.ItemNo?.ElementAtOrDefault(i).GetEfficientString(),
                    Remark = viewModel.ItemRemark?.ElementAtOrDefault(i).GetEfficientString(),
                    Quantity = piece,
                    UnitPrice = unitCost,
                    Amount = viewModel.CostAmount?.ElementAtOrDefault(i) ?? piece * unitCost,
                    SequenceNumber = seqNo++,
                });
            }
            invoice.InvoiceItem = details.ToArray();

            return new InvoiceRoot
            {
                CompanyBan = seller.ReceiptNo,
                ProcessType = Naming.InvoiceProcessType.F0401.ToString(),
                Invoice = new[] { invoice },
            };
        }

        /// <summary>
        /// 發票修改權限：ROLE_SYS 可修改所有發票；ROLE_SELLER 僅可修改本身營業人或代理項下營業人所開立之發票。
        /// </summary>
        private bool CanModifyInvoice(UserProfileWrapper profile, InvoiceItem item)
        {
            if (profile == null)
            {
                return false;
            }

            if (profile.IsSystemAdmin())
            {
                return true;
            }

            // InitializeOrganizationQuery 依角色類別回傳可存取的開立人範圍（自身 / 代理項下）
            return profile.InitializeOrganizationQuery(models!).Any(o => o.CompanyID == item.SellerID);
        }

        /// <summary>
        /// 由既有 InvoiceItem 還原為 InvoiceViewModel，供編輯畫面帶入。
        /// </summary>
        private InvoiceViewModel BuildInvoiceViewModel(InvoiceItem item)
        {
            var viewModel = new InvoiceViewModel
            {
                SellerID = item.SellerID,
                SellerName = item.InvoiceSeller?.Name,
                SellerReceiptNo = item.InvoiceSeller?.ReceiptNo,
                No = item.No,
                TrackCode = item.TrackCode,
                InvoiceDate = item.InvoiceDate,
                InvoiceType = item.InvoiceType,
                CustomsClearanceMark = item.CustomsClearanceMark,
                RandomNo = String.IsNullOrEmpty(item.RandomNo) ? String.Format("{0:0000}", (DateTime.Now.Ticks % 10000)) : item.RandomNo,
                DonateMark = item.InvoiceDonation == null ? "0" : "1",
                NPOBAN = item.InvoiceDonation?.AgencyCode,
                InvoiceProcessType = (Naming.InvoiceProcessType?)item.CDS_Document?.ProcessType,
            };

            var amount = item.InvoiceAmountType;
            if (amount != null)
            {
                viewModel.TaxType = amount.TaxType;
                viewModel.TaxRate = amount.TaxRate;
                viewModel.TaxAmount = amount.TaxAmount;
                viewModel.TotalAmount = amount.TotalAmount;
                viewModel.DiscountAmount = amount.DiscountAmount;
                viewModel.SalesAmount = (amount.SalesAmount ?? 0) + (amount.ZeroTaxSalesAmount ?? 0) + (amount.FreeTaxSalesAmount ?? 0);
            }

            var buyer = item.InvoiceBuyer;
            if (buyer != null)
            {
                viewModel.BuyerReceiptNo = buyer.ReceiptNo == "0000000000" ? null : buyer.ReceiptNo;
                viewModel.BuyerName = buyer.CustomerName ?? buyer.Name;
                viewModel.CustomerID = buyer.CustomerID;
                viewModel.Phone = buyer.Phone;
                viewModel.Address = buyer.Address;
                viewModel.EMail = buyer.EMail;
                viewModel.BuyerMark = (byte?)buyer.BuyerMark;
            }

            var carrier = item.InvoiceCarrier;
            if (carrier != null)
            {
                viewModel.CarrierType = carrier.CarrierType;
                viewModel.CarrierId1 = carrier.CarrierNo;
                viewModel.CarrierId2 = carrier.CarrierNo2;
            }

            var details = item.Product.ToList();
            viewModel.Brief = details.Select(d => (String?)d?.Brief).ToArray();
            viewModel.ItemNo = details.Select(d => d?.InvoiceProductItem.FirstOrDefault()?.ItemNo).ToArray();
            viewModel.ItemRemark = details.Select(d => d?.InvoiceProductItem.FirstOrDefault()?.Remark).ToArray();
            viewModel.Piece = details.Select(d => (int?)d?.InvoiceProductItem.FirstOrDefault()?.Piece).ToArray();
            viewModel.UnitCost = details.Select(d => d?.InvoiceProductItem.FirstOrDefault()?.UnitCost).ToArray();
            viewModel.CostAmount = details.Select(d => d?.InvoiceProductItem.FirstOrDefault()?.CostAmount).ToArray();

            return viewModel;
        }

        public ActionResult UploadData([FromJsonOrForm] InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            return View("~/Views/InvoiceBusiness/UploadData.cshtml");
        }


        public ActionResult PreviewInvoice(InvoiceViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;

            var seller = models.GetTable<Organization>().Where(o => o.CompanyID == viewModel.SellerID).FirstOrDefault();
            if (seller == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "發票開立人錯誤!!");
            }

            viewModel.SellerName = seller.CompanyName;
            viewModel.SellerReceiptNo = seller.ReceiptNo;

            //using (TrackNoManager mgr = new TrackNoManager(new GenericDbContext<ApplicationDbContext>(models.DataContext), seller.CompanyID))
            //{
            //    if (!mgr.ApplyInvoiceDate(viewModel.InvoiceDate.Value))
            //    {
            //        return View("~/Views/Shared/AlertMessage.cshtml", model: String.Format(MessageResources.AlertNullTrackNoInterval, seller.ReceiptNo));
            //    }

            //    viewModel.TrackCode = mgr.InvoiceNoInterval.InvoiceTrackCodeAssignment.InvoiceTrackCode.TrackCode;
            //    viewModel.No = String.Format("{0:00000000}", mgr.PeekInvoiceNo());
            //}

            InvoiceViewModelValidator validator = new InvoiceViewModelValidator(new ModelSource(this.DataSource), seller);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: exception.Message);
            }

            InvoiceItem newItem = validator.InvoiceItem;
            viewModel.TrackCode = newItem.TrackCode;
            viewModel.No = newItem.No;
            viewModel.BuyerName = newItem.InvoiceBuyer.Name;
            viewModel.BuyerReceiptNo = newItem.InvoiceBuyer.ReceiptNo;

            ViewBag.Seller = seller;
            return View("PrintInvoice");
        }

        public ActionResult InitializeCommittingInvoice([FromJsonOrForm] InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            var seller = models.GetTable<Organization>().Where(o => o.CompanyID == viewModel.SellerID).FirstOrDefault();
            if (seller == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "發票開立人錯誤!!");
            }

            return View(seller);
        }


        public ActionResult CommitInvoice([FromJsonOrForm] InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)InitializeCommittingInvoice(viewModel);
            Organization seller = result.Model as Organization;
            if (seller == null)
            {
                return result;
            }

            viewModel.SellerName = seller.CompanyName;
            viewModel.SellerReceiptNo = seller.ReceiptNo;

            InvoiceViewModelValidator validator = new InvoiceViewModelValidator(new ModelSource(this.DataSource), seller);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return Json(new { result = false, message = exception.Message });
            }

            try
            {
                InvoiceItem newItem = validator.InvoiceItem;
                newItem.CDS_Document.ProcessType = (int?)viewModel.InvoiceProcessType;

                if (viewModel.ForPreview == true)
                {
                    return View("~/Views/DataView/Module/InvoiceContent.cshtml", newItem);
                }

                models!.GetTable<InvoiceItem>().Add(newItem);
                newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.已開立, Naming.InvoiceProcessType.F0401);
                if (viewModel.Counterpart == true || !String.IsNullOrEmpty(viewModel.BuyerReceiptNo) || !String.IsNullOrEmpty(viewModel.EMail))
                {
                    //newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.已接收資料待通知, Naming.InvoiceProcessType.F0401);
                }
                models.SubmitInvoiceChanges();

                //EIVONotificationFactory.Notify();

                viewModel.TrackCode = newItem.TrackCode;
                viewModel.No = newItem.No;


                return View("~/Views/InvoiceBusiness/Module/InvoiceCreated.cshtml", newItem);
            }
            catch (Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                return Json(new { result = false, message = ex.Message });
            }


        }

        public ActionResult CommitA0401(InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)InitializeCommittingInvoice(viewModel);
            Organization seller = result.Model as Organization;
            if (seller == null)
            {
                return result;
            }

            viewModel.SellerName = seller.CompanyName;
            viewModel.SellerReceiptNo = seller.ReceiptNo;

            A0401ViewModelValidator validator = new A0401ViewModelValidator(new ModelSource(this.DataSource), seller);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return Json(new { result = false, message = exception.Message });
            }

            InvoiceItem newItem = validator.InvoiceItem;
            newItem.CDS_Document.ProcessType = (int?)viewModel.InvoiceProcessType;
            if (viewModel.ForPreview == true)
            {
                return View("~/Views/DataView/Module/InvoiceContent.cshtml", newItem);
            }

            models!.GetTable<InvoiceItem>().Add(newItem);
            newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.已開立, Naming.InvoiceProcessType.F0401);
            //newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.已接收資料待通知, Naming.InvoiceProcessType.F0401);
            models.SubmitChanges();

            //EIVONotificationFactory.Notify();

            viewModel.TrackCode = newItem.TrackCode;
            viewModel.No = newItem.No;

            return View("~/Views/InvoiceBusiness/Module/A0401Created.cshtml", newItem);

        }

        public ActionResult CommitA0101([FromJsonOrForm] InvoiceViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)InitializeCommittingInvoice(viewModel);
            Organization seller = result.Model as Organization;
            if (seller == null)
            {
                return result;
            }

            viewModel.SellerName = seller.CompanyName;
            viewModel.SellerReceiptNo = seller.ReceiptNo;

            A0101ViewModelValidator validator = new A0101ViewModelValidator(new ModelSource(this.DataSource), seller);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return Json(new { result = false, message = exception.Message });
            }

            InvoiceItem newItem = validator.InvoiceItem;
            newItem.CDS_Document.ProcessType = (int?)viewModel.InvoiceProcessType;
            if (viewModel.ForPreview == true)
            {
                return View("~/Views/DataView/Module/InvoiceContent.cshtml", newItem);
            }

            models!.GetTable<InvoiceItem>().Add(newItem);
            newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.待傳送, Naming.InvoiceProcessType.A0101);
            models.SubmitChanges();

            //EIVONotificationFactory.Notify();

            viewModel.TrackCode = newItem.TrackCode;
            viewModel.No = newItem.No;

            return View("~/Views/InvoiceBusiness/Module/A0401Created.cshtml", newItem);

        }

        public async Task<ActionResult> CommitAllowance([FromJsonOrForm] AllowanceViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;

            if(viewModel == null)
            {
                viewModel = await PrepareViewModelAsync<AllowanceViewModel>();
                ModelState.Clear();
            }

            if (viewModel.KeyID != null)
            {
                viewModel.SellerID = viewModel.DecryptKeyValue();
            }

            AllowanceViewModelValidator<InvoiceItem> validator = new AllowanceViewModelValidator<InvoiceItem>(this.DataSource, null);
            var exception = validator.Validate(viewModel);
            if (exception != null)
            {
                return Json(new { result = false, message = exception.Message });
            }

            InvoiceAllowance newItem = validator.Allowance;
            //newItem.CDS_Document.ProcessType = (int)viewModel.ProcessType;
            models!.GetTable<InvoiceAllowance>().Add(newItem);
            if (newItem.CDS_Document.ProcessType == (int)Naming.InvoiceProcessType.G0401)
            {
                newItem.CDS_Document.PushStepQueueOnSubmit(models, validator.Seller!.StepReadyToAllowanceMIG(), Naming.InvoiceProcessType.G0401);
                //newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.已接收資料待通知, Naming.InvoiceProcessType.G0401);
            }
            else
            {
                newItem.CDS_Document.PushStepQueueOnSubmit(models, Naming.InvoiceStepDefinition.待傳送, Naming.InvoiceProcessType.B0101);
            }
            models.SubmitChanges();

            return View("~/Views/InvoiceBusiness/Module/AllowanceCreated.cshtml", newItem);

        }

        public ActionResult EncryptContent([FromJsonOrForm] String content,String key)
        {
            if (content == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            com.tradevan.qrutil.QREncrypter qrencrypter = new com.tradevan.qrutil.QREncrypter();
            return Content(qrencrypter.AESEncrypt(content, key));
        }

        public async Task<ActionResult> GetInvoiceRequestSampleAsync(InvoiceRequestViewModel viewModel)
        {

            var items = models.GetTable<InvoiceItem>().Where(i => false).Take(100);

            DataSet ds;
            switch (viewModel.ProcessType)
            {
                case Naming.InvoiceProcessType.A0101_Xlsx_Allocation_ByIssuer:
                case Naming.InvoiceProcessType.F0401_Xlsx_Allocation_ByIssuer:
                    ds = items.GetInvoiceDataForIssuer(models);
                    break;

                case Naming.InvoiceProcessType.F0401_Xlsx_Allocation_ByVAC:
                    ds = items.GetInvoiceDataForVAC(models);
                    break;

                case Naming.InvoiceProcessType.F0401_Xlsx_CBE:
                    ds = items.GetInvoiceDataForCBE(models);
                    break;

                case Naming.InvoiceProcessType.F0401_Xlsx:
                default:
                    ds = items.GetInvoiceData(models);
                    break;

            }

            using (var mgr = new InvoiceDataSetManager(models))
            {
                ds.Tables.Add(mgr.InitializeInvoiceResponseTable());
            }

            await ds.SaveAsExcelAsync(Response, String.Format("attachment;filename={0}", HttpUtility.UrlEncode("InvoiceRequestSample.xlsx")));
            ds.Dispose();

            return new EmptyResult();
        }

        public async Task<ActionResult> GetAllowanceRequestSampleAsync()
        {

            var items = models.GetTable<InvoiceAllowance>().Where(i => false).Take(100);
            using (DataSet ds = items.GetAllowanceData(models))
            {
                using (var mgr = new AllowanceDataSetManager(models))
                {
                    ds.Tables.Add(mgr.InitializeAllowanceResponseTable());
                }
                await ds.SaveAsExcelAsync(Response, String.Format("attachment;filename={0}", HttpUtility.UrlEncode("AllowanceRequestSample.xlsx")));
            }

            return new EmptyResult();
        }

        public async Task<ActionResult> GetVoidInvoiceRequestSampleAsync()
        {

            var items = models.GetTable<InvoiceCancellation>().Where(i => false).Take(100);

            using (DataSet ds = items.GetVoidInvoiceData(models))
            {
                using (var mgr = new VoidInvoiceDataSetManager(models))
                {
                    ds.Tables.Add(mgr.InitializeVoidInvoiceResponseTable());
                }

                await ds.SaveAsExcelAsync(Response, String.Format("attachment;filename={0}", HttpUtility.UrlEncode("VoidInvoiceRequestSample.xlsx")));
            }

            return new EmptyResult();
        }


        public async Task<ActionResult> GetVoidAllowanceRequestSampleAsync()
        {

            var items = models.GetTable<InvoiceAllowanceCancellation>().Where(i => false).Take(100);

            using (DataSet ds = items.GetVoidAllowanceData(models))
            {
                using (var mgr = new VoidAllowanceDataSetManager(models))
                {
                    ds.Tables.Add(mgr.InitializeVoidAllowanceResponseTable());
                }

                await ds.SaveAsExcelAsync(Response, String.Format("attachment;filename={0}", HttpUtility.UrlEncode("VoidAllowanceRequestSample.xlsx")));
            }

            return new EmptyResult();
        }

        public async Task<ActionResult> GetFullAllowanceRequestSampleAsync()
        {

            var items = models.GetTable<InvoiceItem>().Where(i => false).Take(100);
                        

            using (DataSet ds = items.GetInvoiceDataForFullAllowance(models))
            {
                using (var mgr = new AllowanceDataSetManager(models))
                {
                    ds.Tables.Add(mgr.InitializeAllowanceResponseTable());
                }
                await ds.SaveAsExcelAsync(Response, String.Format("attachment;filename={0}", HttpUtility.UrlEncode("FullAllowanceRequestSample.xlsx")));
            }

            return new EmptyResult();
        }

        public ActionResult GetInvoiceRequestXmlSample(InvoiceRequestViewModel viewModel)
        {
            bool byIssuer = viewModel.ProcessType == Naming.InvoiceProcessType.F0401_Xml_Allocation_ByIssuer;

            InvoiceRoot sample = new InvoiceRoot
            {
                CompanyBan = "99999999",
                Invoice = new[]
                {
                    new InvoiceRootInvoice
                    {
                        InvoiceNumber = byIssuer ? "AB12345678" : null,
                        InvoiceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                        InvoiceTime = DateTime.Now.ToString("HH:mm:ss"),
                        DataNumber = "SAMPLE0001",
                        SellerId = "99999999",
                        BuyerName = "買受人名稱",
                        BuyerId = "0000000000",
                        InvoiceType = "07",
                        DonateMark = "0",
                        PrintMark = "Y",
                        RandomNumber = "1234",
                        SalesAmount = 952,
                        TaxType = 1,
                        TaxRate = 0.05m,
                        TaxAmount = 48,
                        TotalAmount = 1000,
                        Currency = "TWD",
                        InvoiceItem = new[]
                        {
                            new InvoiceRootInvoiceInvoiceItem
                            {
                                Description = "商品名稱",
                                Quantity = 1,
                                Unit = "式",
                                UnitPrice = 952,
                                Amount = 952,
                                SequenceNumber = 1,
                            }
                        }
                    }
                }
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("InvoiceRequestSample.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetVoidInvoiceRequestXmlSample()
        {
            CancelInvoiceRoot sample = new CancelInvoiceRoot
            {
                CancelInvoice = new[]
                {
                    new CancelInvoiceRootCancelInvoice
                    {
                        CancelInvoiceNumber = "AB12345678",
                        CancelDataNumber = "SAMPLE0001",
                        InvoiceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                        BuyerId = "0000000000",
                        SellerId = "99999999",
                        CancelDate = DateTime.Today.ToString("yyyy/MM/dd"),
                        CancelTime = DateTime.Now.ToString("HH:mm:ss"),
                        CancelReason = "作廢原因",
                    }
                }
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("VoidInvoiceRequestSample.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetAllowanceRequestXmlSample()
        {
            AllowanceRoot sample = new AllowanceRoot
            {
                Allowance = new[]
                {
                    new AllowanceRootAllowance
                    {
                        AllowanceNumber = "AA12345678",
                        DataNumber = "SAMPLE0001",
                        AllowanceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                        SellerId = "99999999",
                        SellerName = "開立人名稱",
                        BuyerId = "0000000000",
                        BuyerName = "買受人名稱",
                        AllowanceType = 1,
                        TaxAmount = 48,
                        TotalAmount = 1000,
                        Currency = "TWD",
                        AllowanceItem = new[]
                        {
                            new AllowanceRootAllowanceAllowanceItem
                            {
                                OriginalInvoiceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                                OriginalInvoiceNumber = "AB12345678",
                                Item = "商品名稱",
                                OriginalDescription = "商品名稱",
                                Quantity = 1,
                                Unit = "式",
                                UnitPrice = 952,
                                Amount = 952,
                                Tax = 48,
                                AllowanceSequenceNumber = 1,
                                TaxType = 1,
                            }
                        }
                    }
                }
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("AllowanceRequestSample.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetVoidAllowanceRequestXmlSample()
        {
            CancelAllowanceRoot sample = new CancelAllowanceRoot
            {
                CancelAllowance = new[]
                {
                    new CancelAllowanceRootCancelAllowance
                    {
                        CancelAllowanceNumber = "AA12345678",
                        BuyerId = "0000000000",
                        SellerId = "99999999",
                        AllowanceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                        CancelReason = "作廢原因",
                        CancelDate = DateTime.Today.ToString("yyyy/MM/dd"),
                        CancelTime = DateTime.Now.ToString("HH:mm:ss"),
                    }
                }
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("VoidAllowanceRequestSample.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetInvoiceRequestMigSample()
        {
            ModelCore.Schema.TurnKey.Invoice.Invoice sample = new ModelCore.Schema.TurnKey.Invoice.Invoice
            {
                Main = new ModelCore.Schema.TurnKey.Invoice.Main
                {
                    InvoiceNumber = "AB12345678",
                    InvoiceDate = DateTime.Today.ToString("yyyyMMdd"),
                    InvoiceTime = DateTime.Now.ToString("HH:mm:ss"),
                    Seller = new ModelCore.Schema.TurnKey.RoleDescription
                    {
                        Identifier = "99999999",
                        Name = "開立人名稱",
                    },
                    Buyer = new ModelCore.Schema.TurnKey.RoleDescription
                    {
                        Identifier = "0000000000",
                        Name = "買受人名稱",
                    },
                    InvoiceType = ModelCore.Schema.TurnKey.Invoice.InvoiceTypeEnum.Item07,
                    DonateMark = ModelCore.Schema.TurnKey.Invoice.DonateMarkEnum.Item0,
                    PrintMark = "Y",
                    RandomNumber = "1234",
                },
                Amount = new ModelCore.Schema.TurnKey.Invoice.Amount
                {
                    SalesAmount = 952,
                    TaxType = ModelCore.Schema.TurnKey.TaxTypeEnum.Item1,
                    TaxRate = 0.05m,
                    TaxAmount = 48,
                    TotalAmount = 1000,
                },
                Details = new[]
                {
                    new ModelCore.Schema.TurnKey.Invoice.DetailsProductItem
                    {
                        Description = "商品名稱",
                        Quantity = 1,
                        Unit = "式",
                        UnitPrice = 952,
                        Amount = 952,
                        SequenceNumber = "1",
                    }
                }
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("InvoiceRequestSample.mig.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetVoidInvoiceRequestMigSample()
        {
            ModelCore.Schema.TurnKey.Invoice.CancelInvoice sample = new ModelCore.Schema.TurnKey.Invoice.CancelInvoice
            {
                CancelInvoiceNumber = "AB12345678",
                InvoiceDate = DateTime.Today.ToString("yyyyMMdd"),
                BuyerId = "0000000000",
                SellerId = "99999999",
                CancelDate = DateTime.Today.ToString("yyyyMMdd"),
                CancelTime = DateTime.Now,
                CancelReason = "作廢原因",
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("VoidInvoiceRequestSample.mig.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetAllowanceRequestMigSample()
        {
            ModelCore.Schema.TurnKey.Allowance.Allowance sample = new ModelCore.Schema.TurnKey.Allowance.Allowance
            {
                Main = new ModelCore.Schema.TurnKey.Allowance.Main
                {
                    AllowanceNumber = "AA12345678",
                    AllowanceDate = DateTime.Today.ToString("yyyyMMdd"),
                    Seller = new ModelCore.Schema.TurnKey.RoleDescription
                    {
                        Identifier = "99999999",
                        Name = "開立人名稱",
                    },
                    Buyer = new ModelCore.Schema.TurnKey.RoleDescription
                    {
                        Identifier = "0000000000",
                        Name = "買受人名稱",
                    },
                    AllowanceType = ModelCore.Schema.TurnKey.Allowance.AllowanceTypeEnum.Item1,
                },
                Amount = new ModelCore.Schema.TurnKey.Allowance.Amount
                {
                    TaxAmount = 48,
                    TotalAmount = 1000,
                },
                Details = new[]
                {
                    new ModelCore.Schema.TurnKey.Allowance.DetailsProductItem
                    {
                        OriginalInvoiceDate = DateTime.Today.ToString("yyyyMMdd"),
                        OriginalInvoiceNumber = "AB12345678",
                        OriginalDescription = "商品名稱",
                        Quantity = 1,
                        Unit = "式",
                        UnitPrice = 952,
                        Amount = 952,
                        Tax = 48,
                        AllowanceSequenceNumber = "1",
                        TaxType = ModelCore.Schema.TurnKey.TaxTypeEnum.Item1,
                    }
                }
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("AllowanceRequestSample.mig.xml")));
            return File(data, "application/xml");
        }

        public ActionResult GetVoidAllowanceRequestMigSample()
        {
            ModelCore.Schema.TurnKey.Allowance.CancelAllowance sample = new ModelCore.Schema.TurnKey.Allowance.CancelAllowance
            {
                CancelAllowanceNumber = "AA12345678",
                AllowanceType = ModelCore.Schema.TurnKey.Allowance.AllowanceTypeEnum.Item1,
                AllowanceDate = DateTime.Today.ToString("yyyyMMdd"),
                BuyerId = "0000000000",
                SellerId = "99999999",
                CancelDate = DateTime.Today.ToString("yyyyMMdd"),
                CancelTime = DateTime.Now,
                CancelReason = "作廢原因",
            };

            byte[] data = Encoding.UTF8.GetBytes(sample.GetXml());
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode("VoidAllowanceRequestSample.mig.xml")));
            return File(data, "application/xml");
        }

        private ActionResult DownloadJsonSample(object envelope, String fileName)
        {
            byte[] data = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(envelope, Formatting.Indented));
            Response.Headers.Append("Content-Disposition", String.Format("attachment;filename={0}", HttpUtility.UrlEncode(fileName)));
            return File(data, "application/json");
        }

        public ActionResult GetInvoiceRequestJsonSample()
        {
            var envelope = new
            {
                InvoiceRoot = new
                {
                    Invoice = new[]
                    {
                        new InvoiceRootInvoice
                        {
                            InvoiceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                            InvoiceTime = DateTime.Now.ToString("HH:mm:ss"),
                            DataNumber = "SAMPLE0001",
                            SellerId = "99999999",
                            BuyerName = "買受人名稱",
                            BuyerId = "0000000000",
                            InvoiceType = "07",
                            DonateMark = "0",
                            PrintMark = "Y",
                            RandomNumber = "1234",
                            SalesAmount = 952,
                            TaxType = 1,
                            TaxRate = 0.05m,
                            TaxAmount = 48,
                            TotalAmount = 1000,
                            Currency = "TWD",
                            InvoiceItem = new[]
                            {
                                new InvoiceRootInvoiceInvoiceItem
                                {
                                    Description = "商品名稱",
                                    Quantity = 1,
                                    Unit = "式",
                                    UnitPrice = 952,
                                    Amount = 952,
                                    SequenceNumber = 1,
                                }
                            }
                        }
                    }
                }
            };

            return DownloadJsonSample(envelope, "InvoiceRequestSample.json");
        }

        public ActionResult GetVoidInvoiceRequestJsonSample()
        {
            var envelope = new
            {
                CancelInvoiceRoot = new
                {
                    CancelInvoice = new[]
                    {
                        new CancelInvoiceRootCancelInvoice
                        {
                            CancelInvoiceNumber = "AB12345678",
                            CancelDataNumber = "SAMPLE0001",
                            InvoiceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                            BuyerId = "0000000000",
                            SellerId = "99999999",
                            CancelDate = DateTime.Today.ToString("yyyy/MM/dd"),
                            CancelTime = DateTime.Now.ToString("HH:mm:ss"),
                            CancelReason = "作廢原因",
                        }
                    }
                }
            };

            return DownloadJsonSample(envelope, "VoidInvoiceRequestSample.json");
        }

        public ActionResult GetAllowanceRequestJsonSample()
        {
            var envelope = new
            {
                AllowanceRoot = new
                {
                    Allowance = new[]
                    {
                        new AllowanceRootAllowance
                        {
                            AllowanceNumber = "AA12345678",
                            DataNumber = "SAMPLE0001",
                            AllowanceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                            SellerId = "99999999",
                            SellerName = "開立人名稱",
                            BuyerId = "0000000000",
                            BuyerName = "買受人名稱",
                            AllowanceType = 1,
                            TaxAmount = 48,
                            TotalAmount = 1000,
                            Currency = "TWD",
                            AllowanceItem = new[]
                            {
                                new AllowanceRootAllowanceAllowanceItem
                                {
                                    OriginalInvoiceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                                    OriginalInvoiceNumber = "AB12345678",
                                    Item = "商品名稱",
                                    OriginalDescription = "商品名稱",
                                    Quantity = 1,
                                    Unit = "式",
                                    UnitPrice = 952,
                                    Amount = 952,
                                    Tax = 48,
                                    AllowanceSequenceNumber = 1,
                                    TaxType = 1,
                                }
                            }
                        }
                    }
                }
            };

            return DownloadJsonSample(envelope, "AllowanceRequestSample.json");
        }

        public ActionResult GetVoidAllowanceRequestJsonSample()
        {
            var envelope = new
            {
                CancelAllowanceRoot = new
                {
                    CancelAllowance = new[]
                    {
                        new CancelAllowanceRootCancelAllowance
                        {
                            CancelAllowanceNumber = "AA12345678",
                            BuyerId = "0000000000",
                            SellerId = "99999999",
                            AllowanceDate = DateTime.Today.ToString("yyyy/MM/dd"),
                            CancelReason = "作廢原因",
                            CancelDate = DateTime.Today.ToString("yyyy/MM/dd"),
                            CancelTime = DateTime.Now.ToString("HH:mm:ss"),
                        }
                    }
                }
            };

            return DownloadJsonSample(envelope, "VoidAllowanceRequestSample.json");
        }

    }

}