using ApplicationResource;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using ModelCore.Helper;
using TaskCenter.Helper.RequestAction;
using TaskCenter.Properties;
using ModelCore.InvoiceManagement;
using Microsoft.AspNetCore.Mvc;
using CommonLib.Core.Utility;
using CommonLib.Utility;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;
using System.Threading.Tasks;
using TaskCenter.Core.DTOs;

namespace TaskCenter.Controllers
{
    public class InvoiceDataController : SampleController
    {
        public ActionResult DeleteProcessRequest([FromJsonOrForm] InvoiceRequestViewModel viewModel)
        {
            if (viewModel.KeyID != null)
            {
                viewModel.TaskID = DecryptKeyValue(viewModel, out bool expired);
                if (expired)
                {
                    ModelState.AddModelError("E1001", ErrorMessage.E1001);
                }
            }

            if (!ModelState.IsValid)
            {
                return Json(new { result = false, errorCode = ModelState.AllErrorKey() });
            }

            var count = models!.ExecuteCommand("delete [proc].ProcessRequest where TaskID = {0}", viewModel.TaskID);
            return Json(new { result = true });

        }

        public ActionResult UploadProcessRequest(InvoiceRequestViewModel viewModel)
        {
            ViewBag.DataItem = viewModel.SaveProcessRequest(this);

            if (!ModelState.IsValid)
            {
                return Json(new { result = false, errorCode = ModelState.AllErrorKey() });
            }

            return Json(new { result = true });
        }

        public async Task<ActionResult> UploadAttachmentAsync()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            viewModel.SaveAttachment(this);
            if (!ModelState.IsValid)
            {
                return Json(new { result = false, errorCode = ModelState.AllErrorKey() });
            }

            AttachmentManager.MatchAttachment();

            return Json(new { result = true });
        }

        public async Task<ActionResult> UploadInvoiceRequestXlsxAsync(InvoiceRequestViewModel viewModel)
        {
            //await Request.SaveAsAsync(Path.Combine(CommonLib.Core.Utility.Logger.LogDailyPath, $"{DateTime.Now.Ticks}.txt"), true);
            await Request.SaveAsAsync(null, true);

            if (!viewModel.ProcessType.HasValue)
            {
                viewModel.ProcessType = Naming.InvoiceProcessType.F0401_Xlsx;
            }

            return UploadProcessRequest(viewModel);

        }

        public async Task<ActionResult> UploadInvoiceRequestXmlAsync(InvoiceRequestViewModel viewModel)
        {
            await Request.SaveAsAsync(null, true);

            if (!viewModel.ProcessType.HasValue)
            {
                viewModel.ProcessType = Naming.InvoiceProcessType.F0401_Xml;
            }

            return UploadProcessRequest(viewModel);

        }

        public ActionResult UploadVoidInvoiceRequestXlsx(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.F0501_Xlsx;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadAllowanceRequestXlsx(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0401_Xlsx;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadFullAllowanceRequestXlsx(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0401_Full_Xlsx;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidAllowanceRequestXlsx(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0501_Xlsx;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidInvoiceRequestXml(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.F0501_Xml;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadAllowanceRequestXml(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0401_Xml;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidAllowanceRequestXml(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0501_Xml;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadInvoiceRequestMig(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.F0401;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidInvoiceRequestMig(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.F0501;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadAllowanceRequestMig(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0401;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidAllowanceRequestMig(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0501;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadInvoiceRequestJson(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.F0401_Json_CBE;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidInvoiceRequestJson(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.F0501_Json;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadAllowanceRequestJson(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0401_Json;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult UploadVoidAllowanceRequestJson(InvoiceRequestViewModel viewModel)
        {
            viewModel.ProcessType = Naming.InvoiceProcessType.G0501_Json;
            return UploadProcessRequest(viewModel);
        }

        public ActionResult GetResource(String path)
        {
            if (path != null)
            {
                String filePath = path.DecryptData().StoreTargetPath();
                if (System.IO.File.Exists(filePath))
                {
                    return PhysicalFile(filePath, "application/octet-stream", Path.GetFileName(filePath));
                }
            }
            return new EmptyResult { };
        }

        //[HttpGet]
        //[HttpPost]
        public async Task<ActionResult> NotifyRequestCompletion()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            var result = CheckAuth(viewModel);
            if (result != null)
            {
                return result;
            }

            var items = models!.GetTable<ProcessRequest>().Where(q => q.AgentID == viewModel.AgentID)
                                .Where(q => q.ProcessCompletionNotification != null);

            if(viewModel.Sender.HasValue)
            {
                items = items.Where(p => p.Sender == viewModel.Sender);
            }

            var list = items.ToList();
            return Json(new NotifyRequestCompletionResultDto
            {
                result = list.Count > 0,
                data = [.. list.Select(q => new ProcessRequestNotificationItemDto
                {
                    TaskID = q.TaskID,
                    ChannelName = q.ProcessTypeNavigation!.ChannelName,
                    ChannelResponse = q.ProcessTypeNavigation!.ChannelResponse,
                    ResponseName = Path.GetFileName(q.ResponsePath),
                    TxnPath = q.ViewModel != null ? JsonConvert.DeserializeObject<InvoiceRequestViewModel>(q.ViewModel)?.StoragePath : null
                })]
            });

        }

        public async Task<ActionResult> NotifyRequestException()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            var authResult = CheckAuth(viewModel);
            if (authResult != null)
            {
                return authResult;
            }

            var items = models!.GetTable<ProcessExceptionNotification>()
                                .Where(q => q.BookingTime.HasValue)
                                .Where(q => q.Task.AgentID == viewModel.AgentID)
                                .Select(q => q.Task)
                                .ToList();

            return Json(new NotifyRequestExceptionResultDto
            {
                result = items.Count > 0,
                data = [.. items.Select(q => new ProcessExceptionNotificationItemDto
                {
                    TaskID = q.TaskID,
                    ChannelName = q.ProcessTypeNavigation!.ChannelName,
                    RequestName = q.RequestPath != null ? Path.GetFileName(q.RequestPath) : null,
                    ExceptionMessage = q.ExceptionLog != null ? q.ExceptionLog.DataContent : null,
                    OriginalData = GetProcessRequestContent(q)
                })]
            });
        }

        private String? GetProcessRequestContent(ProcessRequest requestItem)
        {
            if (requestItem?.RequestPath == null)
            {
                return null;
            }
            String requestPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, requestItem.RequestPath!);
            return requestItem.RequestPath != null && System.IO.File.Exists(requestPath)
                                    ? Convert.ToBase64String(System.IO.File.ReadAllBytes(requestPath))
                                    : null;
        }

        /// <summary>
        /// 兩階段取回處理結果的第一段：只回傳回應檔，不刪除完成通知。
        /// 客戶端寫檔成功後，再呼叫 CommitProcessResponse?ackOnly=true 確認（刪除通知）。
        /// 找不到通知或回應檔時回 204，客戶端據此直接確認，與舊版「刪除後回空白」的結果一致。
        /// 舊版客戶端不會呼叫此端點，不受影響。
        /// </summary>
        public async Task<ActionResult> DownloadProcessResponseAsync()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            var authResult = CheckAuth(viewModel);
            if (authResult != null)
            {
                return authResult;
            }

            var item = models!.GetTable<ProcessRequest>()
                            .Where(q => q.TaskID == viewModel.TaskID)
                            .Where(q => q.AgentID == viewModel.AgentID)
                            .Where(q => q.ProcessCompletionNotification != null)
                            .FirstOrDefault();

            if (item?.ResponsePath == null || !System.IO.File.Exists(item.ResponsePath))
            {
                return NoContent();
            }

            String fileName = Path.GetFileName(item.ResponsePath);
            fileName = fileName.Substring(fileName.IndexOf('_') + 1);
            return PhysicalFile(item.ResponsePath, "application/octet-stream", fileName);
        }

        /// <param name="ackOnly">
        /// true：兩階段的第二段，只刪除完成通知並回 JSON { result }，不再回傳檔案。
        /// false（預設，舊版客戶端）：維持原行為，刪除通知後回傳回應檔。
        /// </param>
        public async Task<ActionResult> CommitProcessResponseAsync([FromQuery] bool ackOnly = false)
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            var authResult = CheckAuth(viewModel);
            if (authResult != null)
            {
                return authResult;
            }

            var result = models!.ExecuteCommand(@"
                        DELETE FROM [proc].ProcessCompletionNotification
                        FROM              [proc].ProcessCompletionNotification INNER JOIN
                                                    [proc].ProcessRequest ON [proc].ProcessCompletionNotification.TaskID = [proc].ProcessRequest.TaskID
                        WHERE          ([proc].ProcessCompletionNotification.TaskID = {0}) AND ([proc].ProcessRequest.AgentID = {1})", viewModel.TaskID, viewModel.AgentID);

            if (ackOnly)
            {
                return Json(new { result = result > 0 });
            }

            if (result > 0)
            {
                var item = models.GetTable<ProcessRequest>().Where(q => q.TaskID == viewModel.TaskID).FirstOrDefault();
                if (item != null && System.IO.File.Exists(item.ResponsePath))
                {
                    String fileName = Path.GetFileName(item.ResponsePath);
                    fileName = fileName.Substring(fileName.IndexOf('_') + 1);
                    return PhysicalFile(item.ResponsePath, "application/octet-stream", fileName);
                }
            }
            return new EmptyResult { };
        }

        public async Task<ActionResult> CommitProcessExceptionAsync()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            var authResult = CheckAuth(viewModel);
            if (authResult != null)
            {
                return authResult;
            }

            var result = models!.ExecuteCommand(@"
                        DELETE FROM [proc].ProcessExceptionNotification
                        FROM              [proc].ProcessExceptionNotification INNER JOIN
                                                    [proc].ProcessRequest ON [proc].ProcessExceptionNotification.TaskID = [proc].ProcessRequest.TaskID
                        WHERE          ([proc].ProcessExceptionNotification.TaskID = {0}) AND ([proc].ProcessRequest.AgentID = {1})", viewModel.TaskID, viewModel.AgentID);

            return Json(new { result = result > 0 });
        }        

        private readonly static String[] _DeleteMIGQ = {
            @"DELETE FROM [proc].DataProcessQueue
                WHERE   (DocID = {0}) AND (StepID = {1})",
             };

        private const int MAX_ITEMS = 100;

        public InvoiceDataController(IServiceProvider serviceProvider, ILoggerFactory loggerFactory) : base(serviceProvider, loggerFactory)
        {
        }

        public async Task<ActionResult> RetrieveMIGResponseAsync()
        {
            //await Request.SaveAsAsync(Path.Combine(CommonLib.Core.Utility.Logger.LogDailyPath, $"{DateTime.Now.Ticks}.txt"), true);
            await Request.SaveAsAsync(null, true);

            MIGResponseViewModel? viewModel = await PrepareViewModelAsync<MIGResponseViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            var authResult = CheckAuth(viewModel);
            if (authResult != null)
            {
                return authResult;
            }

            void deleteMIG(int docID)
            {
                foreach (var sqlCmd in _DeleteMIGQ)
                {
                    if (models!.ExecuteCommand(sqlCmd, docID, (int)Naming.InvoiceStepDefinition.回傳MIG) > 0)
                    {
                        return;
                    }
                }
            }

            if (viewModel.LastReceivedKey != null)
            {
                foreach (var docID in viewModel.LastReceivedKey)
                {
                    deleteMIG(docID);
                }
            }

            IQueryable<InvoiceItem> invoiceItems;
            IQueryable<InvoiceAllowance> allowanceItems;
            viewModel = new MIGResponseViewModel
            {
                AgentID = viewModel.AgentID,
                ProcessType = viewModel.ProcessType,
            };

            switch (viewModel.ProcessType)
            {
                case Naming.InvoiceProcessType.F0401:
                case Naming.InvoiceProcessType.A0401:
                    invoiceItems = models!.GetInvoiceByAgent(models!.GetTable<InvoiceItem>(), viewModel.AgentID ?? -1);
                    var resultItems = models.GetTable<DataProcessQueue>()
                                        .Where(d => d.ProcessType == (int)Naming.InvoiceProcessType.F0401)
                                        .Where(d => d.StepID == (int)Naming.InvoiceStepDefinition.回傳MIG)
                                        .Where(d => invoiceItems.Any(i => i.InvoiceID == d.DocID))
                                        .Take(MAX_ITEMS);
                    var migC0401 = resultItems.ToList();
                    viewModel.LastReceivedKey = migC0401.Select(d => d.DocID).ToArray();
                    viewModel.Items = migC0401
                        .Select(d => 
                        new MIGContent 
                        {
                            DocID = d.DocID,
                            DocDate = d.Doc.DocDate,
                            No = d.Doc.InvoiceItem?.InvoiceNo(),
                            ReceiptNo = d.Doc.InvoiceItem?.Seller?.ReceiptNo,
                            MIG = d.Doc.InvoiceItem?.CreateF0401().GetXml()
                        }).ToArray();
                    break;

                case Naming.InvoiceProcessType.C0501:
                case Naming.InvoiceProcessType.F0501:
                case Naming.InvoiceProcessType.A0501:
                    invoiceItems = models!.GetInvoiceByAgent(models!.GetTable<InvoiceItem>(), viewModel.AgentID ?? -1);
                    var resultItems2 = models!.GetTable<DataProcessQueue>()
                                        .Where(d => d.ProcessType == (int)Naming.InvoiceProcessType.F0501)
                    .Where(d => d.StepID == (int)Naming.InvoiceStepDefinition.回傳MIG)
                    .Where(d => invoiceItems.Any(i => i.InvoiceID == d.Doc.DerivedDocument.SourceID))
                                        .Take(MAX_ITEMS);
                    var migC0501 = resultItems2.ToList();
                    viewModel.LastReceivedKey = migC0501.Select(d => d.DocID).ToArray();
                    viewModel.Items = migC0501
                        .Select(d =>
                        new MIGContent
                        {
                            DocID = d.DocID,
                            DocDate = d.Doc.DocDate,
                            No = (d.Doc.DerivedDocument?.ParentDocument?.InvoiceItem ?? d.Doc.InvoiceItem)?.InvoiceNo(),
                            ReceiptNo = (d.Doc.DerivedDocument?.ParentDocument?.InvoiceItem ?? d.Doc.InvoiceItem)?.Seller?.ReceiptNo,
                            MIG = (d.Doc.DerivedDocument?.ParentDocument?.InvoiceItem ?? d.Doc.InvoiceItem)?.CreateF0501()?.OuterXml
                        }).ToArray();
                    break;

                case Naming.InvoiceProcessType.D0401:
                case Naming.InvoiceProcessType.G0401:
                case Naming.InvoiceProcessType.B0401:
                    allowanceItems = models!.GetAllowanceByAgent(viewModel.AgentID ?? -1);
                    var resultItems1 = models!.GetTable<DataProcessQueue>()
                                        .Where(d => d.ProcessType == (int)Naming.InvoiceProcessType.G0401)
                                        .Where(d => d.StepID == (int)Naming.InvoiceStepDefinition.回傳MIG)
                                        .Where(d => allowanceItems.Any(i => i.AllowanceID == d.DocID))
                                        .Take(MAX_ITEMS);
                    var migD0401 = resultItems1.ToList();
                    viewModel.LastReceivedKey = migD0401.Select(d => d.DocID).ToArray();
                    viewModel.Items = migD0401
                        .Select(d =>
                        new MIGContent
                        {
                            DocID = d.DocID,
                            DocDate = d.Doc.DocDate,
                            No = d.Doc.InvoiceAllowance?.AllowanceNumber,
                            ReceiptNo = d.Doc.InvoiceAllowance?.InvoiceAllowanceSeller?.ReceiptNo,
                            MIG = d.Doc.InvoiceAllowance?.CreateG0401().OuterXml
                        }).ToArray();
                    break;

                case Naming.InvoiceProcessType.D0501:
                case Naming.InvoiceProcessType.G0501:
                case Naming.InvoiceProcessType.B0501:
                    allowanceItems = models!.GetAllowanceByAgent(viewModel.AgentID ?? -1);
                    var resultItems3 = models!.GetTable<DataProcessQueue>()
                                        .Where(d => d.ProcessType == (int)Naming.InvoiceProcessType.G0501)
                    .Where(d => d.StepID == (int)Naming.InvoiceStepDefinition.回傳MIG)
                    .Where(d => allowanceItems.Any(i => i.AllowanceID == d.Doc.DerivedDocument.SourceID))
                                        .Take(MAX_ITEMS);
                    var migD0501 = resultItems3.ToList();
                    viewModel.LastReceivedKey = migD0501.Select(d => d.DocID).ToArray();
                    viewModel.Items = migD0501
                        .Select(d =>
                        new MIGContent
                        {
                            DocID = d.DocID,
                            DocDate = d.Doc.DocDate,
                            No = (d.Doc.DerivedDocument?.ParentDocument?.InvoiceAllowance ?? d.Doc.InvoiceAllowance)?.AllowanceNumber,
                            ReceiptNo = (d.Doc.DerivedDocument?.ParentDocument?.InvoiceAllowance ?? d.Doc.InvoiceAllowance)?.InvoiceAllowanceSeller?.ReceiptNo,
                            MIG = (d.Doc.DerivedDocument?.ParentDocument?.InvoiceAllowance ?? d.Doc.InvoiceAllowance)?.CreateG0501()?.OuterXml
                        }).ToArray();
                    break;

            }

            return Content(viewModel.JsonStringify(), "application/json");

        }

        private ActionResult? CheckAuth(AuthQueryViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            if (viewModel.KeyID != null)
            {
                viewModel.AgentID = DecryptKeyValue(viewModel, out bool expired);
                if (expired)
                {
                    return Json(new { result = false, message = ErrorMessage.E1001 });
                }
            }
            return null;
        }

        public async Task<ActionResult> UploadMIGAsync()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            viewModel.StoreMIG(this);

            if (!ModelState.IsValid)
            {
                return Json(new { result = false, errorCode = ModelState.AllErrorKey() });
            }

            return Json(new { result = true });
        }

        public async Task<ActionResult> CheckMIGAsync()
        {
            InvoiceRequestViewModel? viewModel = await PrepareViewModelAsync<InvoiceRequestViewModel>();

            if (viewModel == null)
            {
                return BadRequest("Invalid request data.");
            }

            viewModel.StoreMIG(this);

            if (!ModelState.IsValid)
            {
                return Json(new { result = false, errorCode = ModelState.AllErrorKey() });
            }

            return Json(viewModel);
        }

    }
}