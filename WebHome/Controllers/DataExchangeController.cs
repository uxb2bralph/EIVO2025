using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using Microsoft.AspNetCore.Mvc;

using WebHome.Models.ViewModel;
using ClosedXML.Excel;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Helper;

using ModelCore.DataExchange;
using CommonLib.Utility;
using Newtonsoft.Json;
using System.Threading.Tasks;
using WebHome.Helper;
using ModelCore.Models.ViewModel;
using Microsoft.AspNetCore.Authorization;
using WebHome.Helper.Security.Authorization;
using CommonLib.Core.Utility;
using System.Linq.Dynamic.Core;
using System.Reflection;
using System.Data.Linq;
using ModelCore.InvoiceManagement;
using Microsoft.Extensions.DependencyInjection;
using WebHome.Infrastructure.BackgroundTasks;

namespace WebHome.Controllers
{
    [Authorize]
    public class DataExchangeController : SampleController<InvoiceItem>
    {
        public DataExchangeController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        // GET: DataExchange
        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS })]
        public ActionResult Index()
        {
            return View("~/Views/DataExchange/Index.cshtml");
        }

        public ActionResult UpdateBuyer(bool? issueNotification)
        {
            var profile = HttpContext.GetUser();

            try
            {
                var buyerDetails = Request.Form.Files["InvoiceBuyer"];
                if (buyerDetails != null)
                {
                    using var input = buyerDetails.OpenReadStream();
                    using(XLWorkbook xlwb = new XLWorkbook(input))
                    {
                        InvoiceBuyerExchange exchange = new InvoiceBuyerExchange();
                        switch ((Naming.RoleID)profile.CurrentUserRole.RoleID)
                        {
                            case Naming.RoleID.ROLE_SYS:
                                exchange.ExchangeData(xlwb);
                                break;
                            case Naming.RoleID.ROLE_SELLER:
                            case Naming.RoleID.ROLE_NETWORKSELLER:
                                exchange.ExchangeData(xlwb, item =>
                                {
                                    return item.SellerID == profile.CurrentUserRole.OrganizationCategory.CompanyID
                                        || item.CDS_Document.DocumentOwner.OwnerID == profile.CurrentUserRole.OrganizationCategory.CompanyID;
                                });
                                break;
                            default:
                                break;
                        }

                        if (issueNotification == true && exchange.EffectiveItems.Count > 0)
                        {
                            exchange.EffectiveItems.Select(i => i.InvoiceID)
                                .NotifyIssuedInvoice(true);
                        }

                        String result = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, Guid.NewGuid().ToString() + ".xslx");
                        xlwb.SaveAs(result);
                        return PhysicalFile(result, "application/octet-stream", "修改買受人資料(回應).xlsx");
                    }
                }
                ViewBag.AlertMessage = "檔案錯誤!!";
            }
            catch(Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                ViewBag.AlertMessage = ex.ToString();
            }
            return View("Index");
        }

        public ActionResult UpdateBuyerInfo(bool? issueNotification)
        {
            ActionResult result = UpdateBuyer(issueNotification);
            if(result is PhysicalFileResult)
            {
                return View("~/Views/DataExchange/Module/UpdateBuyerInfo.cshtml", result);
            }
            else
            {
                return View("~/Views/Shared/AlertMessage.cshtml");
            }
        }


        public ActionResult UpdateTrackCode()
        {
            var profile = HttpContext.GetUser();

            try
            {
                var xlFile = Request.Form.Files["TrackCode"];
                if (xlFile != null)
                {
                    using var input = xlFile.OpenReadStream();
                    using (XLWorkbook xlwb = new XLWorkbook(input))
                    {
                        TrackCodeExchange exchange = new TrackCodeExchange();
                        switch ((Naming.RoleID)profile.CurrentUserRole.RoleID)
                        {
                            case Naming.RoleID.ROLE_SYS:
                                exchange.ExchangeData(xlwb);
                                break;
                            default:
                                break;
                        }

                        String result = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, Guid.NewGuid().ToString() + ".xslx");
                        xlwb.SaveAs(result);
                        return PhysicalFile(result, "application/octet-stream", "修改發票字軌(回應).xlsx");
                    }
                }
                ViewBag.AlertMessage = "檔案錯誤!!";
            }
            catch (Exception ex)
            {
                CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                ViewBag.AlertMessage = ex.ToString();
            }
            return View("Index");
        }

        public ActionResult GetResource(String path)
        {
            if (path != null)
            {
                String filePath = path.DecryptData();
                if (System.IO.File.Exists(filePath))
                {
                    return PhysicalFile(filePath, "application/octet-stream", Path.GetFileName(filePath));
                }
            }
            return new EmptyResult { };
        }

        public ActionResult DownloadResource(AttachmentViewModel viewModel)
        {
            if (viewModel.KeyID != null)
            {
                viewModel = JsonConvert.DeserializeObject<AttachmentViewModel>(viewModel.KeyID.DecryptData());
            }

            ViewBag.ViewModel = viewModel;

            if (System.IO.File.Exists(viewModel.FileName))
            {
                return PhysicalFile(viewModel.FileName,
                    viewModel.ContentType ?? "application/octet-stream",
                    viewModel.FileDownloadName ?? Path.GetFileName(viewModel.FileName));
            }
            else
            {
                return new EmptyResult { };
            }
        }

        public ActionResult CheckResource([FromJsonOrForm] AttachmentViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            if (viewModel.KeyID != null)
            {
                viewModel = JsonConvert.DeserializeObject<AttachmentViewModel>(viewModel.KeyID.DecryptData())!;
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel!.FileName?.CanReadFile() == true)
            {
                return Json(new { result = true, viewModel.KeyID });
            }
            else if (viewModel.TaskID.HasValue)
            {
                var taskItem = models!.GetTable<ProcessRequest>().Where(p => p.TaskID == viewModel.TaskID).FirstOrDefault();
                if (taskItem != null)
                {
                    if (taskItem.ResponsePath != null && System.IO.File.Exists(taskItem.ResponsePath))
                    {
                        return Json(new { result = true, KeyID = viewModel.JsonStringify().EncryptData() });
                    }

                    return Json(new { result = false, KeyID = viewModel.JsonStringify().EncryptData(), message = taskItem.ExceptionLog?.DataContent });

                }
            }

            return Json(new { result = false, KeyID = viewModel.JsonStringify().EncryptData() });
        }

        public ActionResult CheckProcessRequest([FromJsonOrForm] AttachmentViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            if (viewModel.KeyID != null)
            {
                viewModel.TaskID = viewModel.DecryptKeyValue();
            }

            ViewBag.ViewModel = viewModel;
            var item = models!.GetTable<ProcessRequest>().Where(p => p.TaskID == viewModel.TaskID).FirstOrDefault();
            return Json(new { result = item?.ProcessComplete.HasValue, item?.ProcessComplete });

        }


        /// <summary>
        /// 匯入可攜式發票資料檔（由「匯出發票資料」產生）：接受 .gz / .gzip / .ndjson。
        /// 上傳檔存檔後排入背景作業執行 <see cref="ModelCore.Portable.IPortableDataService.ImportInvoicesAsync(Stream, ModelCore.Portable.PortableImportOptions?, System.Threading.CancellationToken)"/>，
        /// 回傳下載提示，完成後可下載匯入結果（CSV）。
        /// </summary>
        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS })]
        public Task<ActionResult> ImportPortableInvoice()
            => EnqueuePortableImportAsync(ModelCore.DTOs.Portable.PortableKind.Invoice, "發票");

        /// <summary>
        /// 匯入可攜式折讓資料檔：接受 .gz / .gzip / .ndjson，流程同 <see cref="ImportPortableInvoice"/>。
        /// 折讓的原發票以號碼比對目的端既有發票，請先匯入發票再匯入折讓。
        /// </summary>
        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS })]
        public Task<ActionResult> ImportPortableAllowance()
            => EnqueuePortableImportAsync(ModelCore.DTOs.Portable.PortableKind.Allowance, "折讓");

        private async Task<ActionResult> EnqueuePortableImportAsync(string kind, string kindName)
        {
            if (Request.Form.Files.Count <= 0)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "請選擇匯入檔!!");
            }

            var file = Request.Form.Files[0];
            if (!ModelCore.Portable.PortableFile.IsAcceptedFileName(file.FileName))
            {
                return View("~/Views/Shared/AlertMessage.cshtml",
                    model: $"匯入檔格式須為 {string.Join(" / ", ModelCore.Portable.PortableFile.AcceptedExtensions)}!!");
            }

            String uploadedFile = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath,
                $"{DateTime.Now.Ticks}_{Path.GetFileName(file.FileName)}");
            await using (var output = System.IO.File.Create(uploadedFile))
            {
                await file.CopyToAsync(output);
            }

            var profile = HttpContext.GetUser();
            ProcessRequest processItem = new ProcessRequest
            {
                Sender = profile?.Entity.UID,
                SubmitDate = DateTime.Now,
                ProcessStart = DateTime.Now,
                ResponsePath = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, $"{Guid.NewGuid()}.csv"),
            };
            models!.GetTable<ProcessRequest>().Add(processItem);
            models.SubmitChanges();

            int taskID = processItem.TaskID;
            String resultFile = processItem.ResponsePath;
            var factory = HttpContext.RequestServices.GetRequiredService<ModelCore.Portable.IPortableDataServiceFactory>();
            HttpContext.EnqueueBackgroundWork($"DataExchange/ImportPortable{kind}",
                token => new ValueTask(WebHome.Infrastructure.BackgroundTasks.PortableImportJob.RunAsync(
                    factory, kind, taskID, uploadedFile, resultFile, token)));

            return View("~/Views/Shared/Module/PromptCheckDownload.cshtml",
                    new AttachmentViewModel
                    {
                        TaskID = taskID,
                        FileName = resultFile,
                        FileDownloadName = $"{kindName}匯入結果_{DateTime.Now:yyyyMMddHHmmss}.csv",
                        ContentType = "text/csv",
                    });
        }

        public async Task<ActionResult> ImportInvoice()
        {
            var userProfile = HttpContext.GetUser();

            if (Request.Form.Files.Count <= 0)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "請選擇匯入檔!!");
            }

            var file = Request.Form.Files[0];
            String fileName = Path.Combine(CommonLib.Core.Utility.FileLogger.Logger.LogDailyPath, DateTime.Now.Ticks + "_" + Path.GetFileName(file.FileName));
            ViewBag.ImportFile = fileName;
            String content;
            using var input =Request.Form.Files[0].OpenReadStream();
            using (StreamReader reader = new StreamReader(input))
            {
                content = reader.ReadToEnd();
            }

            InvoiceEntity[] items = await Task.Run<InvoiceEntity[]>(() =>
                {
                    InvoiceEntity[] result = null;
                    try
                    {
                        result = JsonConvert.DeserializeObject<InvoiceEntity[]>(content);
                        if (result != null && result.Length > 0)
                        {
                            Parallel.ForEach(result, item =>
                            {
                                try
                                {
                                    item.Save();
                                }
                                catch (Exception ex)
                                {
                                    CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                                    item.Status = Naming.UploadStatusDefinition.匯入失敗;
                                    item.Reason = ex.Message;
                                }
                            });

                            System.IO.File.WriteAllText(fileName, JsonConvert.SerializeObject(result));
                        }
                    }
                    catch (Exception ex)
                    {
                        CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                    }
                    return result;
                });

            return View("~/Views/DataExchange/Module/ImportInvoiceResult.cshtml", items);

        }

        public ActionResult MaintainData([FromJsonOrForm] DataTableQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            return View("~/Views/DataExchange/MaintainData.cshtml");
        }

        Type PrepareDataTable(DataTableQueryViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            viewModel.TableName = viewModel.TableName.GetEfficientString();
            if (viewModel.TableName == null)
            {
                ModelState.AddModelError("Message", "請選擇資料表!!");
                return null;
            }

            String typeName = typeof(ApplicationDbContext).AssemblyQualifiedName.Replace("ApplicationDbContext", viewModel.TableName);
            var type = Type.GetType(typeName);
            if (type == null)
            {
                ModelState.AddModelError("Message", "資料表錯誤!!");
                return null;
            }

            return type;
        }


        public ActionResult ShowDataTable([FromJsonOrForm] DataTableQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            var type = PrepareDataTable(viewModel);
            if (type == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: ModelState.ErrorMessage());
            }

            ViewBag.TableType = type;

            IQueryable items = models.GetTable(type);
            if (viewModel.DataItem != null && viewModel.DataItem.Length > 0)
            {
                items = BuildQuery(viewModel.DataItem, type, items);
            }
            viewModel.RecordCount = items?.Count();

            if (viewModel.PageIndex.HasValue)
            {
                viewModel.PageIndex--;
                return View("~/Views/DataExchange/Module/DataItemList.cshtml", items);
            }
            else
            {
                viewModel.PageIndex = 0;
                return View("~/Views/DataExchange/Module/DataTableQueryResult.cshtml", items);
            }

        }

        private static IQueryable BuildQuery(DataTableColumn[] fields, Type type, IQueryable items)
        {
            foreach (DataTableColumn field in fields)
            {
                PropertyInfo? propertyInfo = type.GetProperty(field.Name);
                var columnAttribute = propertyInfo?.GetColumnAttribute();
                if (columnAttribute != null)
                {
                    String fieldValue = field.Value.GetEfficientString();
                    if (fieldValue == null)
                    {
                        continue;
                    }
                    var t = propertyInfo!.PropertyType;
                    if (t == typeof(String))
                    {
                        items = items.Where($"{propertyInfo.Name}.StartsWith(@0)", fieldValue);
                    }
                    else
                    {
                        items = items.Where($"{propertyInfo.Name} == @0", Convert.ChangeType(fieldValue, propertyInfo.PropertyType));
                    }
                }
            }

            return items;
        }

        public ActionResult DataItem(DataTableQueryViewModel viewModel)
        {
            var type = PrepareDataTable(viewModel);
            if (type == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: ModelState.ErrorMessage());
            }

            ViewBag.TableType = type;
            IQueryable items = ViewBag.DataTable = models.GetTable(type);
            //var items = dataTable.Cast<dynamic>(); 

            dynamic dataItem;
            if (viewModel.KeyItem?.Any(k => k.Name != null && k.Value != null) == true)
            {
                items = BuildQuery(viewModel.KeyItem, type, items);
            }
            else
            {
                items = items.Where(" 1 = 0");
            }
            //var key = viewModel.KeyItem?.Where(k => k.Name != null && k.Value != null);
            //if (key?.Any() == true)
            //{
            //    int idx = 0;
            //    String sqlCmd = String.Concat(items.ToString(),
            //                        " where ",
            //                        String.Join(" and ", key.Select(k => $"{k.Name} = {{{idx++}}}")));
            //    var paramValues = key.Select(k => k.Value).ToArray();
            //    dataItem = ((IEnumerable<dynamic>)models.DataContext.ExecuteQuery(type, sqlCmd, paramValues))
            //                    .FirstOrDefault();
            //}
            //else
            //{
            //    dataItem = items.FirstOrDefault();
            //}

            dataItem = items.FirstOrDefault();

            return View("~/Views/DataExchange/Module/DataItem.cshtml", dataItem);
        }

        public ActionResult EditItem([FromJsonOrForm] DataTableQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)DataItem(viewModel);
            result.ViewName = "~/Views/DataExchange/Module/EditItem.cshtml";
            return result;
        }

        public ActionResult CommitItem(DataTableQueryViewModel viewModel)
        {
            ViewResult result = (ViewResult)DataItem(viewModel);
            Type type = ViewBag.TableType as Type;
            if (type == null)
            {
                return result;
            }

            IQueryable dataTable = ViewBag.DataTable as IQueryable;
            dynamic dataItem = result.Model;

            if (dataItem == null)
            {
                dataItem = Activator.CreateInstance(type);
                models.DataContext.Add((object)dataItem);
            }

            if (viewModel.DataItem != null)
            {
                foreach (DataTableColumn field in viewModel.DataItem)
                {
                    PropertyInfo propertyInfo = type.GetProperty(field.Name);
                    if (propertyInfo != null && propertyInfo.CanWrite)
                    {
                        object value = field.Value != null
                                        ? Convert.ChangeType(field.Value, propertyInfo.PropertyType)
                                        : null;
                        propertyInfo.SetValue(dataItem, value, null);
                    }
                }
            }

            models.SubmitChanges();
            return View("~/Views/DataExchange/Module/DataItem.cshtml", dataItem);
        }

        public ActionResult DeleteItem(DataTableQueryViewModel viewModel)
        {
            var type = PrepareDataTable(viewModel);
            if (type == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: ModelState.ErrorMessage());
            }

            ViewBag.TableType = type;
            IQueryable dataTable = ViewBag.DataTable = models.GetTable(type);

            if (viewModel.KeyItems != null)
            {
                foreach (var keyItem in viewModel.KeyItems)
                {
                    DataTableColumn[] keyData = JsonConvert.DeserializeObject<DataTableColumn[]>(keyItem.DecryptData());
                    dynamic item = BuildQuery(keyData, type, (IQueryable)dataTable).FirstOrDefault();
                    if (item != null)
                    {
                        models.DataContext.Remove((object)item);
                        models.SubmitChanges();
                    }
                }
            }

            return Json(new { result = true });
        }

    }
}