using System;
using WebHome.Infrastructure.Auditing;
using System.Collections.Generic;
using System.Data;
using System.Data.Linq;
using System.Data.SqlClient;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web;
using Microsoft.AspNetCore.Mvc;

using System.Xml;


using ClosedXML.Excel;
using WebHome.Helper;
using WebHome.Models;
using WebHome.Models.ViewModel;
using ModelCore.Models.ViewModel;
using WebHome.Properties;
using ModelCore.DataEntity;
using ModelCore.Helper;
using ModelCore.InvoiceManagement;
using ModelCore.Locale;

using CommonLib.Utility;
using ModelCore.Helper;
using ModelCore.Security;
using CommonLib.Core.Utility;

namespace WebHome.Controllers
{
    // 系統以 HTTP 呼叫產生通知信內容（PortalExtensionMethods、NotifyIssuedInvoiceUrl 等），非使用者操作；
    // 觸發通知的使用者操作本身已有稽核紀錄
    [NoAudit]
    public class NotificationController : SampleController<InvoiceItem>
    {
        public NotificationController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        // GET: Notification
        public ActionResult IssueAllowance([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.id = viewModel.DecryptKeyValue();
            }

            var item = models!.GetTable<InvoiceAllowance>().Where(a => a.AllowanceID == viewModel.id).FirstOrDefault();
            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }


            return View("~/Views/Notification/IssueAllowance.cshtml", item);
        }

        public ActionResult DataUploadExceptionList([FromJsonOrForm] ExceptionLogQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            var items = models.GetTable<ExceptionLog>().Where(g => g.ExceptionReplication != null);

            if (viewModel.CompanyID.HasValue)
                items = items.Where(g => g.CompanyID == viewModel.CompanyID);
            if (viewModel.MaxLogID.HasValue)
                items = items.Where(g => g.LogID <= viewModel.MaxLogID);

            return View("~/Views/Notification/DataUploadExceptionList.cshtml", items);
        }

        public ActionResult IssueA0401([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            //Request.SaveAsAsync(Path.Combine(Logger.LogDailyPath,$"{DateTime.Now.Ticks}.txt"), includeHeader: true).Wait();
            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.id = viewModel.DecryptKeyValue();
            }

            var item = models.GetTable<InvoiceItem>().Where(a => a.InvoiceID == viewModel.id).FirstOrDefault();
            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            return View("~/Views/Notification/IssueA0401.cshtml", item);
        }

        public ActionResult CommissionedToReceiveA0401([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)IssueA0401(viewModel);
            InvoiceItem item = result.Model as InvoiceItem;

            if (item == null)
                return result;

            return View("~/Views/Notification/CommissionedToReceiveA0401.cshtml", item);

        }

        public ActionResult NotifyToReceiveA0401([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)IssueA0401(viewModel);
            InvoiceItem item = result.Model as InvoiceItem;

            if (item == null)
                return result;

            return View("~/Views/Notification/NotifyToReceiveA0401.cshtml", item);

        }

        public ActionResult ActivateUser([FromJsonOrForm] UserProfileViewModel viewModel, [FromQuery] string? token)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            if (viewModel.KeyID != null)
            {
                viewModel.UID = viewModel.DecryptKeyValue();
            }

            var item = models.GetTable<UserProfile>().Where(u => u.UID == viewModel.UID).FirstOrDefault();
            if (item == null)
            {
                item = models.GetTable<UserProfile>().Where(u => u.PID == viewModel.PID).FirstOrDefault();
            }

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            // 本端點由系統以匿名 HTTP 呼叫，無法要求登入，故只接受附有系統簽章的請求；寄送次數由觸發寄信的頁面限制
            if (!ActivationMailToken.IsValid(token, item.UID, viewModel.ResetPass == true))
            {
                CommonLib.Core.Utility.FileLogger.Logger.Warn($"帳號通知信的簽章無效或逾期而未寄送，UID={item.UID}");
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            if (item.ResetUserPassword == null)
            {
                item.ResetUserPassword = new ResetUserPassword { };
            }
            item.ResetUserPassword.ResetID = ResetLink.Create();

            if (viewModel.ResetPass == true)
            {
                item.UserProfileStatus.CurrentLevel = (int)Naming.MemberStatusDefinition.Wait_For_Check;
            }

            models.SubmitChanges();

            viewModel.ResetID = item.ResetUserPassword.ResetID;

            return View("~/Views/Notification/ActivateUser.cshtml", item);

        }

        public ActionResult IssueC0401([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)IssueA0401(viewModel);
            InvoiceItem item = result.Model as InvoiceItem;

            if (item == null)
                return result;

            return View("~/Views/Notification/IssueC0401.cshtml", item);
        }

        public ActionResult IssueC0701([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)IssueA0401(viewModel);
            InvoiceItem item = result.Model as InvoiceItem;

            if (item == null)
                return result;

            return View("~/Views/Notification/IssueC0701.cshtml", item);
        }


        public ActionResult IssueWinningInvoice([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)IssueA0401(viewModel);
            InvoiceItem item = result.Model as InvoiceItem;

            if (item == null)
                return result;

            return View("~/Views/Notification/IssueWinningInvoice.cshtml", item);
        }

        public ActionResult IssueC0501([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.id = viewModel.DecryptKeyValue();
            }

            var item = models!.GetTable<DerivedDocument>().Where(d => d.DocID == viewModel.id || d.SourceID == viewModel.id)
                .Select(d => d.ParentDocument.InvoiceItem).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            return View("~/Views/Notification/IssueC0501.cshtml", item);
        }

        public ActionResult IssueAllowanceCancellation([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.id = viewModel.DecryptKeyValue();
            }

            var item = models!.GetTable<DerivedDocument>().Where(d => d.DocID == viewModel.id || d.SourceID == viewModel.id)
                .Select(d => d.ParentDocument.InvoiceAllowance).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            return View("~/Views/Notification/IssueAllowanceCancellation.cshtml", item);
        }

        public ActionResult IssueCustomMessage([FromJsonOrForm] DocumentQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            return View("IssueCustomMessage");
        }

        public ActionResult NotifyProcessException([FromJsonOrForm] ProcessRequestQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            var profile = HttpContext.GetUser();

            if (viewModel.KeyID != null)
            {
                viewModel.TaskID = viewModel.DecryptKeyValue();
            }

            ProcessRequest item = models.GetTable<ProcessRequest>().Where(r => r.TaskID == viewModel.TaskID).FirstOrDefault();
            if (item != null)
            {
                return View("~/Views/Notification/NotifyProcessException.cshtml", item);
            }

            return Content("Data not found!!");
        }

        public ActionResult SendDailyReport([FromJsonOrForm] InquireInvoiceViewModel viewModel)
        {
            if (viewModel == null)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            Organization item = models.GetTable<Organization>().Where(c => c.CompanyID == viewModel.SellerID)
                .FirstOrDefault();

            if (item == null)
            {
                viewModel.ReceiptNo = viewModel.ReceiptNo.GetEfficientString();
                item = models.GetTable<Organization>().Where(c => c.ReceiptNo == viewModel.ReceiptNo)
                        .FirstOrDefault();
            }

            if (item == null)
            {
                ModelState.AddModelError("SellerID", "未指定營業人!!");
            }

            if (!ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            if(!viewModel.DateFrom.HasValue)
            {
                viewModel.DateFrom = DateTime.Today.AddDays(-1);
            }

            if (!viewModel.DateTo.HasValue)
            {
                viewModel.DateTo = viewModel.DateFrom;
            }

            return View("~/Views/Notification/SendDailyReport.cshtml", item);

        }

        public ActionResult SendMessage([FromJsonOrForm] MailMessageViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            return View("~/Views/Notification/SendMessage.cshtml");
        }

        public ActionResult CommitMessage([FromJsonOrForm] MailMessageViewModel viewModel)
        {
            if (viewModel == null)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.CompanyID = viewModel.DecryptKeyValue();
            }

            Organization item = models.GetTable<Organization>().Where(c => c.CompanyID == viewModel.CompanyID)
                .FirstOrDefault();

            if (item == null)
            {
                ModelState.AddModelError("CompanyID", "未指定營業人!!");
            }

            viewModel.Subject = viewModel.Subject.GetEfficientString();
            if (viewModel.Subject == null)
            {
                ModelState.AddModelError("Subject", "請輸入信件主旨!!");
            }

            if (!ModelState.IsValid)
            {
                return View("~/Views/Shared/ReportInputError.cshtml");
                //return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            return View("~/Views/Notification/IssueGeneralMessage.cshtml", item);

        }

        public ActionResult NotifyTwoFactorSettings([FromJsonOrForm] UserProfileViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;

            // 登入前即可使用；已登入的管理者可能連續替多個帳號重送，只限制匿名來源
            if (User.Identity?.IsAuthenticated != true
                && !LoginThrottle.TryAcquireMail(HttpContext.Connection.RemoteIpAddress))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: LoginThrottle.MailBlockedMessage);
            }

            if (viewModel.KeyID != null)
            {
                viewModel.UID = viewModel.DecryptKeyValue();
            }

            var item = models.GetTable<UserProfile>().Where(u => u.UID == viewModel.UID).FirstOrDefault();
            if (item == null)
            {
                item = models.GetTable<UserProfile>().Where(u => u.PID == viewModel.PID).FirstOrDefault();
            }

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            if (!LoginThrottle.TryAcquireMail("2fa", item.UID))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: LoginThrottle.MailBlockedMessage);
            }

            item = item.PrepareTwoFactorKey(models);

            return View("~/Views/Notification/NotifyTwoFactorSettings.cshtml", item);

        }

        public ActionResult NotifySystemAnnouncement(String[] mailTo)
        {
            return View("~/Views/Notification/NotifySystemAnnouncement.cshtml", mailTo);
        }

        public ActionResult NotifyLowerInvoiceNoStock([FromJsonOrForm] OrganizationViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.CompanyID = viewModel.DecryptKeyValue();
            }

            Organization item = models.GetTable<Organization>()
                    .Where(o => o.CompanyID == viewModel.CompanyID).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            return View("~/Views/Notification/NotifyLowerInvoiceNoStock.cshtml", item);
        }

    }

}