using CommonLib.Core.Utility;
using CommonLib.Security.UseCrypto;
using CommonLib.Utility;
using Microsoft.AspNetCore;
using ModelCore.DataEntity;
using ModelCore.Helper;
using ModelCore.InvoiceManagement;
using ModelCore.InvoiceManagement.ErrorHandle;
using ModelCore.InvoiceManagement.InvoiceProcess;
using ModelCore.Locale;
using ModelCore.Schema.EIVO;
using ModelCore.Schema.TXN;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Policy;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml;

namespace Business.Helper.InvoiceProcessor
{
    public static class InvoiceManagerExtensions
    {
        public static void UploadInvoiceAutoTrackNo(this InvoiceManagerV2 models, XmlDocument uploadData,Root result,out OrganizationToken? token)
        {
            UploadInvoice(models, uploadData, result, out token, UploadInvoiceAutoTrackNoCore);
        }

        public static void UploadInvoice(this InvoiceManagerV2 models, XmlDocument uploadData, Root result, out OrganizationToken? token)
        {
            UploadInvoice(models, uploadData, result, out token, UploadInvoiceCore);
        }


        public static void UploadInvoiceAutoTrackNo(this InvoiceManagerV2 models, Root result, OrganizationToken token, InvoiceRoot invoice)
        {
            try
            {
                UploadInvoiceAutoTrackNoCore(models, result, token, invoice);

                //EIVONotificationFactory.Notify();
                
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                result.Result.message = ex.GetBaseException().Message;
            }
        }

        private static void UploadInvoice(this InvoiceManagerV2 models, XmlDocument uploadData, Root result, out OrganizationToken? token, Action<InvoiceManagerV2, Root, OrganizationToken, InvoiceRoot> proc)
        {
            token = null;

            try
            {
                CryptoUtility crypto = new CryptoUtility();
                uploadData.PreserveWhitespace = true;
                if (crypto.VerifyXmlSignature(uploadData))
                {
                    InvoiceRoot invoice = ParseUploadData(uploadData.TrimAll());
                    ///憑證資料檢查
                    ///
                    token = models.GetTable<OrganizationToken>().Where(t => t.Thumbprint == crypto.SignerCertificate.Thumbprint).FirstOrDefault();
                    if (token != null)
                    {
                        proc(models, result, token, invoice);
                    }
                    else
                    {
                        result.Result.message = "營業人憑證資料驗證不符!!";
                    }
                }
                else
                {
                    result.Result.message = "發票資料簽章不符!!";
                }

                //EIVONotificationFactory.Notify();
                
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                result.Result.message = ex.GetBaseException().Message;
            }
        }

        /// <summary>
        /// 反序列化上傳的發票資料；失敗時改以可辨識的訊息回報(含出錯的發票號碼與實際原因)，
        /// 避免 XmlSerializer 僅回覆 "There is an error in the XML document."。
        /// </summary>
        private static InvoiceRoot ParseUploadData(XmlNode uploadData)
        {
            try
            {
                return uploadData.ConvertTo<InvoiceRoot>();
            }
            catch (Exception ex)
            {
                throw new InvalidDataException($"發票資料格式錯誤!!{DescribeInvalidInvoice(uploadData)}原因:{ex.GetBaseException().Message}", ex);
            }
        }

        /// <summary>
        /// 逐筆試解析以找出出錯的發票，僅在解析失敗時執行。
        /// </summary>
        private static String DescribeInvalidInvoice(XmlNode uploadData)
        {
            try
            {
                XmlNodeList? items = uploadData.SelectNodes("//Invoice");
                if (items == null)
                {
                    return String.Empty;
                }

                for (int idx = 0; idx < items.Count; idx++)
                {
                    XmlNode item = items[idx]!;
                    XmlDocument probe = new XmlDocument();
                    probe.AppendChild(probe.CreateElement("InvoiceRoot"));
                    probe.DocumentElement!.AppendChild(probe.ImportNode(item, true));

                    try
                    {
                        probe.ConvertTo<InvoiceRoot>();
                    }
                    catch
                    {
                        return $"(第 {idx + 1} 筆,發票號碼:{item.SelectSingleNode("InvoiceNumber")?.InnerText})";
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex);
            }

            return String.Empty;
        }

        private static void UploadInvoiceAutoTrackNoCore(this InvoiceManagerV2 models, Root result, OrganizationToken token, InvoiceRoot invoice)
        {
            models.IgnoreDuplicateDataNumberException = token.Company.OrganizationStatus?.IgnoreDuplicatedDataNumber == true;

            List<AutomationItem> automation = new List<AutomationItem>();
            var items = models.SaveUploadInvoiceAutoTrackNo(invoice, token);
            if (items.Count > 0)
            {
                result.Response = new RootResponse
                {
                    InvoiceNo =
                    items.Select(d => new RootResponseInvoiceNo
                    {
                        Value = invoice.Invoice[d.Key].DataNumber,
                        Description = d.Value.Message,
                        ItemIndexSpecified = true,
                        ItemIndex = d.Key
                    }).ToArray()
                };

                //失敗Response
                automation.AddRange(items.Select(d => new AutomationItem
                {
                    Description = d.Value.Message,
                    Status = 0,
                    Invoice = new AutomationItemInvoice
                    {
                        DataNumber = invoice.Invoice[d.Key].DataNumber,
                        SellerId = invoice.Invoice[d.Key].SellerId
                    }
                }));

                if (ExceptionNotification.SendNotification != null)
                {
                    ThreadPool.QueueUserWorkItem(ExceptionNotification.SendNotification!,
                        new ExceptionInfo
                        {
                            Token = token,
                            ExceptionItems = items,
                            InvoiceData = invoice
                        });
                }
            }
            else
            {
                result.Result.value = 1;
            }

            //成功Response
            if (models.EventItems != null && models.EventItems.Count > 0)
            {
                if (token.Company.OrganizationStatus.DownloadDataNumber == true)
                {
                    automation.AddRange(models.EventItems.Select(i => new AutomationItem
                    {
                        Description = "",
                        Status = 1,
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = i.InvoiceSeller.ReceiptNo,
                            InvoiceNumber = i.TrackCode + i.No,
                            DataNumber = i.InvoicePurchaseOrder.OrderNo,
                            InvoiceDate = String.Format("{0:yyyy/MM/dd}", i.InvoiceDate),
                            InvoiceTime = String.Format("{0:HH:mm:ss}", i.InvoiceDate),
                            EncData = i.BuildEncryptedData(),
                            InvoiceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewInvoice}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                            InvoicePdf = $"{ModelExtension.Properties.AppSettings.Default.InvoicePdfUrl}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                        }
                    }));
                }
                else
                {
                    automation.AddRange(models.EventItems.Select(i => new AutomationItem
                    {
                        Description = "",
                        Status = 1,
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = i.InvoiceSeller.ReceiptNo,
                            InvoiceNumber = i.TrackCode + i.No,
                            DataNumber = i.InvoicePurchaseOrder.OrderNo,
                            InvoiceDate = String.Format("{0:yyyy/MM/dd}", i.InvoiceDate),
                            InvoiceTime = String.Format("{0:HH:mm:ss}", i.InvoiceDate),
                            CarrierType = i.InvoiceCarrier?.CarrierType,
                            CarrierNo = i.InvoiceCarrier?.CarrierNo,
                            CarrierNo2 = i.InvoiceCarrier?.CarrierNo2,
                            InvoiceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewInvoice}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                            InvoicePdf = $"{ModelExtension.Properties.AppSettings.Default.InvoicePdfUrl}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                        }
                    }));
                }
            }

            ApplyCustomization(token, invoice, items, models.EventItems, automation);
            result.Automation = automation.ToArray();
        }

        /// <summary>
        /// 客製化營業人（<see cref="InvoiceProcessExtensions.EnableCustomization"/>，例如 Triumph）的開立發票回覆調整：
        /// 成功筆補上 SAP 四欄①②（<see cref="AutomationItemInvoice.OriginalReference"/>、<see cref="AutomationItemInvoice.SapBilling"/>，皆為本筆 SAP 單據號碼），
        /// 補齊 DataNumber、發票日期與時間（一般開立的回覆原本沒有），並依請求檔順序（ItemIndex）排列。
        /// 非客製化營業人完全不調整：先列失敗、再列成功，欄位維持原樣。
        /// </summary>
        /// <param name="failures">失敗筆，key 為請求檔中的索引；<paramref name="automation"/> 前 <c>failures.Count</c> 筆即依此列舉順序加入。</param>
        /// <param name="succeeded">成功筆；<paramref name="automation"/> 接在失敗筆之後，依此順序加入。</param>
        private static void ApplyCustomization(OrganizationToken token, InvoiceRoot invoice, Dictionary<int, Exception> failures, IList<InvoiceItem>? succeeded, List<AutomationItem> automation)
        {
            if (token.Company?.EnableCustomization() != true || invoice?.Invoice == null)
            {
                return;
            }

            // 成功筆以發票號碼（一般開立）或 SAP 單據號碼（自動配號）對回請求檔索引
            var pending = new Dictionary<string, Queue<int>>();
            void enqueue(string? key, int index)
            {
                if (String.IsNullOrEmpty(key))
                {
                    return;
                }
                if (!pending.TryGetValue(key, out var queue))
                {
                    pending[key] = queue = new Queue<int>();
                }
                queue.Enqueue(index);
            }

            for (int index = 0; index < invoice.Invoice.Length; index++)
            {
                if (failures.ContainsKey(index))
                {
                    continue;
                }
                enqueue($"I:{invoice.Invoice[index].InvoiceNumber}", index);
                enqueue($"D:{invoice.Invoice[index].DataNumber}", index);
            }

            int? dequeue(string? key)
            {
                return key != null && pending.TryGetValue(key, out var queue) && queue.Count > 0 ? queue.Dequeue() : (int?)null;
            }

            var failedKeys = failures.Keys.ToList();
            var ordered = automation.Select((item, position) =>
            {
                int index;
                if (position < failedKeys.Count)
                {
                    index = failedKeys[position];
                    if (item.Invoice != null)
                    {
                        item.Invoice.DataNumber ??= invoice.Invoice[index].DataNumber;
                    }
                }
                else
                {
                    var data = item.Invoice;
                    int successPosition = position - failedKeys.Count;
                    if (data != null && succeeded != null && successPosition < succeeded.Count)
                    {
                        var source = succeeded[successPosition];
                        data.DataNumber ??= source.InvoicePurchaseOrder?.OrderNo;
                        data.InvoiceDate ??= String.Format("{0:yyyy/MM/dd}", source.InvoiceDate);
                        data.InvoiceTime ??= String.Format("{0:HH:mm:ss}", source.InvoiceDate);
                    }
                    index = dequeue(String.IsNullOrEmpty(data?.InvoiceNumber) ? null : $"I:{data!.InvoiceNumber}")
                        ?? dequeue(String.IsNullOrEmpty(data?.DataNumber) ? null : $"D:{data!.DataNumber}")
                        ?? int.MaxValue;

                    if (data != null)
                    {
                        data.OriginalReference = data.DataNumber;
                        data.SapBilling = data.DataNumber;
                    }
                }
                return (index, position, item);
            })
            .OrderBy(t => t.index)
            .ThenBy(t => t.position)
            .Select(t => t.item)
            .ToList();

            automation.Clear();
            automation.AddRange(ordered);
        }

        private static void UploadInvoiceCore(this InvoiceManagerV2 models, Root result, OrganizationToken token, InvoiceRoot invoice)
        {
            models.IgnoreDuplicateDataNumberException = token.Company.OrganizationStatus?.IgnoreDuplicatedDataNumber == true;

            List<AutomationItem> automation = new List<AutomationItem>();
            var items = models.SaveUploadInvoice(invoice, token);

            if (items.Count > 0)
            {
                result.Response = new RootResponse
                {
                    InvoiceNo =
                    items.Select(d => new RootResponseInvoiceNo
                    {
                        Value = invoice.Invoice[d.Key].InvoiceNumber,
                        Description = d.Value.Message,
                        ItemIndexSpecified = true,
                        ItemIndex = d.Key
                    }).ToArray()
                };

                //失敗Response
                automation.AddRange(items.Select(d => new AutomationItem
                {
                    Description = d.Value.Message,
                    Status = 0,
                    Invoice = new AutomationItemInvoice
                    {
                        InvoiceNumber = invoice.Invoice[d.Key].InvoiceNumber,
                        SellerId = invoice.Invoice[d.Key].SellerId
                    }
                }));

                ThreadPool.QueueUserWorkItem(ExceptionNotification.SendNotification,
                    new ExceptionInfo
                    {
                        Token = token,
                        ExceptionItems = items,
                        InvoiceData = invoice
                    });
            }
            else
            {
                result.Result.value = 1;
            }

            //成功Response
            if (models.EventItems != null && models.EventItems.Count > 0)
            {
                if (token.Company.OrganizationStatus.DownloadDataNumber == true)
                {
                    automation.AddRange(models.EventItems.Select(i => new AutomationItem
                    {
                        Description = "",
                        Status = 1,
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = i.InvoiceSeller.ReceiptNo,
                            InvoiceNumber = i.TrackCode + i.No,
                            EncData = i.BuildEncryptedData(),
                            InvoiceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewInvoice}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                            InvoicePdf = $"{ModelExtension.Properties.AppSettings.Default.InvoicePdfUrl}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}"
                        },
                    }));
                }
                else
                {
                    automation.AddRange(models.EventItems.Select(i => new AutomationItem
                    {
                        Description = "",
                        Status = 1,
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = i.InvoiceSeller.ReceiptNo,
                            InvoiceNumber = i.TrackCode + i.No,
                            EncData = i.BuildEncryptedData(),
                            InvoiceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewInvoice}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                            InvoicePdf = $"{ModelExtension.Properties.AppSettings.Default.InvoicePdfUrl}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                        }
                    }));
                }
            }

            ApplyCustomization(token, invoice, items, models.EventItems, automation);
            result.Automation = automation.ToArray();

        }

        public static void BindProcessedItem(this InvoiceManagerV2 manager, ProcessRequest requestItem)
        {
            if (manager.HasItem)
            {
                foreach (var newItem in manager.EventItems)
                {
                    //if (newItem.CDS_Document.ProcessRequestDocument == null)
                    //{
                    //    newItem.CDS_Document.ProcessRequestDocument = new ProcessRequestDocument
                    //    {
                    //        TaskID = requestItem.TaskID
                    //    };
                    //}
                    manager.ExecuteCommand(@"
                        INSERT INTO [proc].ProcessRequestDocument
                                (TaskID, DocID)
                        SELECT  {0}, {1}
                        WHERE          (NOT EXISTS
                                            (SELECT          NULL
                                                FROM               [proc].ProcessRequestDocument AS p
                                                WHERE           (DocID = {1})))", 
                        requestItem.TaskID, newItem.InvoiceID);
                }
                //manager.SubmitChanges();
            }
        }

        public static void UploadInvoiceCancellation(this InvoiceManagerV2 models, XmlDocument uploadData, Root result)
        {
            try
            {
                CryptoUtility crypto = new CryptoUtility();
                uploadData.PreserveWhitespace = true;
                if (crypto.VerifyXmlSignature(uploadData))
                {
                    CancelInvoiceRoot item = uploadData.TrimAll().ConvertTo<CancelInvoiceRoot>();
                    ///憑證資料檢查
                    ///
                    var token = models.GetTable<OrganizationToken>().Where(t => t.Thumbprint == crypto.SignerCertificate.Thumbprint).FirstOrDefault();
                    if (token != null)
                    {
                        UploadInvoiceCancellation(models, result, item, token);
                    }
                    else
                    {
                        result.Result.message = "營業人憑證資料驗證不符!!";
                    }
                }
                else
                {
                    result.Result.message = "發票資料簽章不符!!";
                }
                
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                result.Result.message = ex.GetBaseException().Message;
            }
        }

        public static void UploadInvoiceCancellation(this InvoiceManagerV2 models, Root result, CancelInvoiceRoot item, OrganizationToken token)
        {
            List<AutomationItem> automation = new List<AutomationItem>();
            var items = models.SaveUploadInvoiceCancellation(item, token);
            if (items.Count > 0)
            {
                result.Response = new RootResponse
                {
                    InvoiceNo =
                    items.Select(d => new RootResponseInvoiceNo
                    {
                        // 以原發票單據號碼(Data number)作廢時沒有發票號碼，改回覆 Data number 供對帳
                        Value = item.CancelInvoice[d.Key].CancelInvoiceNumber ?? item.CancelInvoice[d.Key].CancelDataNumber,
                        Description = d.Value.Message,
                        ItemIndexSpecified = true,
                        ItemIndex = d.Key,
                        StatusCode = (d.Value is MarkToRetryException) ? "R01" : null,
                    }).ToArray()
                };

                automation.AddRange(items.Select(d => new AutomationItem
                {
                    Description = d.Value.Message,
                    Status = 0,
                    CancelInvoice = new AutomationItemCancelInvoice
                    {
                        CancelInvoiceNumber = item.CancelInvoice[d.Key].CancelInvoiceNumber ?? item.CancelInvoice[d.Key].CancelDataNumber,
                        SellerId = item.CancelInvoice[d.Key].SellerId
                    }
                }));

                var notifyingItems = new Dictionary<int, Exception>();
                foreach (var v in items.Where(d => !(d.Value is MarkToRetryException)))
                {
                    notifyingItems.Add(v.Key, v.Value);
                }
                if (notifyingItems.Count > 0)
                {
                    ThreadPool.QueueUserWorkItem(ExceptionNotification.SendNotification,
                                                        new ExceptionInfo
                                                        {
                                                            Token = token,
                                                            ExceptionItems = notifyingItems,
                                                            CancelInvoiceData = item
                                                        });
                }
            }
            else
            {
                result.Result.value = 1;
            }

            if (models.EventItems != null && models.EventItems.Count > 0)
            {
                automation.AddRange(models.EventItems.Select(d => new AutomationItem
                {
                    Description = "",
                    Status = 1,
                    CancelInvoice = new AutomationItemCancelInvoice
                    {
                        CancelInvoiceNumber = d.TrackCode + d.No,
                        SellerId = d.InvoiceSeller?.ReceiptNo
                    }
                }));
            }

            ApplyCancellationCustomization(token, item, items, models.EventItems, automation);
            result.Automation = automation.ToArray();
        }

        /// <summary>
        /// 客製化營業人（<see cref="InvoiceProcessExtensions.EnableCustomization"/>，例如 Triumph）的作廢發票回覆調整（規格 v7 第 4.5 節）：
        /// 每筆補上 DataNumber（請求檔第11欄當次 SAP 作廢單號，原樣回傳）；
        /// 成功筆另補作廢日期、時間與 SAP 四欄①②（<see cref="AutomationItemCancelInvoice.OriginalReference"/> = 原發票開立時之 SAP 單據號碼，
        /// <see cref="AutomationItemCancelInvoice.SapBilling"/> = 同 DataNumber）；
        /// 失敗筆的發票號碼與 SAP 四欄留空；並依請求檔順序排列。
        /// 非客製化營業人完全不調整：先列失敗、再列成功，欄位維持原樣。
        /// </summary>
        /// <param name="failures">失敗筆，key 為請求檔中的索引；<paramref name="automation"/> 前 <c>failures.Count</c> 筆即依此列舉順序加入。</param>
        /// <param name="succeeded">成功筆（含重複作廢而略過者），依請求檔順序對應未失敗的索引；<paramref name="automation"/> 接在失敗筆之後，依此順序加入。</param>
        private static void ApplyCancellationCustomization(OrganizationToken token, CancelInvoiceRoot request, Dictionary<int, Exception> failures, IList<InvoiceItem>? succeeded, List<AutomationItem> automation)
        {
            if (token.Company?.EnableCustomization() != true || request?.CancelInvoice == null)
            {
                return;
            }

            // SaveUploadInvoiceCancellation 每筆不是失敗就是成功，成功筆依請求檔順序加入 EventItems
            var succeededIndexes = Enumerable.Range(0, request.CancelInvoice.Length)
                .Where(index => !failures.ContainsKey(index))
                .ToList();

            var failedKeys = failures.Keys.ToList();
            var ordered = automation.Select((entry, position) =>
            {
                int index;
                var data = entry.CancelInvoice;
                if (position < failedKeys.Count)
                {
                    index = failedKeys[position];
                    if (data != null)
                    {
                        // 失敗筆：發票號碼及 SAP 四欄留空，只回 DataNumber 供 SAP 對應
                        data.CancelInvoiceNumber = null;
                        data.DataNumber = request.CancelInvoice[index].OrderNo;
                    }
                }
                else
                {
                    int successPosition = position - failedKeys.Count;
                    index = successPosition < succeededIndexes.Count ? succeededIndexes[successPosition] : int.MaxValue;
                    if (data != null && index != int.MaxValue)
                    {
                        var invoice = succeeded != null && successPosition < succeeded.Count ? succeeded[successPosition] : null;
                        var cancelDate = invoice?.InvoiceCancellation?.CancelDate;
                        data.DataNumber = request.CancelInvoice[index].OrderNo;
                        data.CancelDate = cancelDate.HasValue ? String.Format("{0:yyyy/MM/dd}", cancelDate) : null;
                        data.CancelTime = cancelDate.HasValue ? String.Format("{0:HH:mm:ss}", cancelDate) : null;
                        data.OriginalReference = invoice?.InvoicePurchaseOrder?.OrderNo;
                        data.SapBilling = data.DataNumber;
                    }
                }
                return (index, position, entry);
            })
            .OrderBy(t => t.index)
            .ThenBy(t => t.position)
            .Select(t => t.entry)
            .ToList();

            automation.Clear();
            automation.AddRange(ordered);
        }

        public static void UploadAllowance(this InvoiceManagerV2 models, XmlDocument uploadData, Root result, Naming.InvoiceProcessType? processType = null)
        {
            try
            {
                CryptoUtility crypto = new CryptoUtility();

                uploadData.PreserveWhitespace = true;
                if (crypto.VerifyXmlSignature(uploadData))
                {
                    AllowanceRoot allowance = processType.HasValue
                        ? models.ConvertToAllowanceRoot(uploadData, processType.Value)
                        : uploadData.TrimAll().ConvertTo<AllowanceRoot>();

                    ///憑證資料檢查
                    ///
                    var token = models.GetTable<OrganizationToken>().Where(t => t.Thumbprint == crypto.SignerCertificate.Thumbprint).FirstOrDefault();
                    if (token != null)
                    {
                        models.UploadAllowance(result, allowance, token);
                    }
                    else
                    {
                        result.Result.message = "營業人憑證資料驗證不符!!";
                    }
                }
                else
                {
                    result.Result.message = "發票資料簽章不符!!";
                }
                
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                result.Result.message = ex.GetBaseException().Message;
            }

        }

        public static void UploadAllowance(this InvoiceManagerV2 models, Root result, AllowanceRoot allowance, OrganizationToken token)
        {
            List<AutomationItem> automation = new List<AutomationItem>();
            var items = models.SaveUploadAllowance(allowance, token);
            if (items.Count > 0)
            {
                result.Response = new RootResponse
                {
                    InvoiceNo =
                    items.Select(d => new RootResponseInvoiceNo
                    {
                        Value = allowance.Allowance[d.Key].AllowanceNumber,
                        Description = d.Value.Message,
                        ItemIndexSpecified = true,
                        ItemIndex = d.Key
                    }).ToArray()
                };

                automation.AddRange(items.Select(d => new AutomationItem
                {
                    Description = d.Value.Message,
                    Status = 0,
                    Allowance = new AutomationItemAllowance
                    {
                        AllowanceNumber = allowance.Allowance[d.Key].AllowanceNumber,
                        SellerId = allowance.Allowance[d.Key].SellerId,
                    },
                }));

                ThreadPool.QueueUserWorkItem(ExceptionNotification.SendNotification,
                    new ExceptionInfo
                    {
                        Token = token,
                        ExceptionItems = items,
                        AllowanceData = allowance
                    });
            }
            else
            {
                result.Result.value = 1;
            }

            if (models.EventItems_Allowance != null && models.EventItems_Allowance.Count() > 0)
            {
                //上傳後折讓
                automation.AddRange(models.EventItems_Allowance.Select(d => new AutomationItem
                {
                    Description = "",
                    Status = 1,
                    Allowance = new AutomationItemAllowance
                    {
                        AllowanceNumber = d.AllowanceNumber,
                        SellerId = d.InvoiceAllowanceSeller!.ReceiptNo,
                        AllowanceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewAllowance}?keyID={HttpUtility.UrlEncode(d.AllowanceID.EncryptKey())}",
                        AllowancePdf = $"{ModelExtension.Properties.AppSettings.Default.AllowancePdfUrl}?keyID={HttpUtility.UrlEncode(d.AllowanceID.EncryptKey())}",
                    },
                }));
            }

            ApplyAllowanceCustomization(token, allowance, items, models.EventItems_Allowance, automation);
            result.Automation = automation.ToArray();
        }

        /// <summary>
        /// 客製化營業人（<see cref="InvoiceProcessExtensions.EnableCustomization"/>，例如 Triumph）的折讓回覆調整（規格 v7 第 4.5 節）：
        /// 每筆補上 DataNumber（請求檔第15欄當次 SAP 貸項單號，原樣回傳）；
        /// 成功筆另補折讓日期、SapBilling（同 DataNumber），並就每張原發票各回一組 OriginalReference、OriginalInvoiceNumber；
        /// 失敗筆的 SAP 四欄留空；並依請求檔順序排列。
        /// 非客製化營業人完全不調整：先列失敗、再列成功，欄位維持原樣。
        /// </summary>
        /// <param name="failures">失敗筆，key 為請求檔中的索引；<paramref name="automation"/> 前 <c>failures.Count</c> 筆即依此列舉順序加入。</param>
        /// <param name="succeeded">成功筆（含重複折讓而略過者）；<paramref name="automation"/> 接在失敗筆之後，依此順序加入。</param>
        private static void ApplyAllowanceCustomization(OrganizationToken token, AllowanceRoot request, Dictionary<int, Exception> failures, IList<InvoiceAllowance>? succeeded, List<AutomationItem> automation)
        {
            if (token.Company?.EnableCustomization() != true || request?.Allowance == null)
            {
                return;
            }

            // 成功筆以折讓證明單號碼對回請求檔中尚未對應的索引
            var pending = Enumerable.Range(0, request.Allowance.Length)
                .Where(index => !failures.ContainsKey(index))
                .ToList();

            var failedKeys = failures.Keys.ToList();
            var ordered = automation.Select((entry, position) =>
            {
                int index;
                var data = entry.Allowance;
                if (position < failedKeys.Count)
                {
                    index = failedKeys[position];
                    data.DataNumber = request.Allowance[index].OrderNo;
                }
                else
                {
                    var source = succeeded![position - failedKeys.Count];
                    int found = pending.FindIndex(i => request.Allowance[i].AllowanceNumber == source.AllowanceNumber);
                    if (found < 0)
                    {
                        return (index: int.MaxValue, position, entry);
                    }
                    index = pending[found];
                    pending.RemoveAt(found);

                    data.DataNumber = request.Allowance[index].OrderNo;
                    data.AllowanceDate = source.AllowanceDate.HasValue ? String.Format("{0:yyyy/MM/dd}", source.AllowanceDate) : null;
                    data.SapBilling = data.DataNumber;
                    // 同一張原發票的多筆明細只回一組，依明細順序排列
                    data.SetOriginalInvoices(source.InvoiceAllowanceDetails
                        .OrderBy(d => d.No)
                        .GroupBy(d => d.InvoiceNo)
                        .Select(g => (
                            g.SelectMany(d => d.InvoiceAllowanceAccounting)
                                .Select(a => a.Invoice?.InvoicePurchaseOrder?.OrderNo)
                                .FirstOrDefault(orderNo => orderNo != null),
                            g.Key)));
                }
                return (index, position, entry);
            })
            .OrderBy(t => t.index)
            .ThenBy(t => t.position)
            .Select(t => t.entry)
            .ToList();

            automation.Clear();
            automation.AddRange(ordered);
        }

        public static void UploadAllowanceCancellation(this InvoiceManagerV2 models, XmlDocument uploadData, Root result)
        {
            try
            {
                CryptoUtility crypto = new CryptoUtility();
                uploadData.PreserveWhitespace = true;
                if (crypto.VerifyXmlSignature(uploadData))
                {
                    CancelAllowanceRoot item = uploadData.TrimAll().ConvertTo<CancelAllowanceRoot>();
                    using (InvoiceManagerV3 mgr = new InvoiceManagerV3())
                    {
                        ///憑證資料檢查
                        ///
                        var token = mgr.GetTable<OrganizationToken>().Where(t => t.Thumbprint == crypto.SignerCertificate.Thumbprint).FirstOrDefault();
                        if (token != null)
                        {
                            models.UploadAllowanceCancellation(result, item, token);
                        }
                        else
                        {
                            result.Result.message = "營業人憑證資料驗證不符!!";
                        }
                    }
                }
                else
                {
                    result.Result.message = "發票資料簽章不符!!";
                }

                //EIVONotificationFactory.Notify();
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                result.Result.message = ex.GetBaseException().Message;
            }

        }

        public static void UploadAllowanceCancellation(this InvoiceManagerV2 models, Root result, CancelAllowanceRoot item, OrganizationToken token)
        {
            List<AutomationItem> automation = new List<AutomationItem>();
            var items = models.SaveUploadAllowanceCancellation(item, token);
            if (items.Count > 0)
            {
                result.Response = new RootResponse
                {
                    InvoiceNo =
                    items.Select(d => new RootResponseInvoiceNo
                    {
                        Value = item.CancelAllowance[d.Key].CancelAllowanceNumber,
                        Description = d.Value.Message,
                        ItemIndexSpecified = true,
                        ItemIndex = d.Key
                    }).ToArray()
                };

                automation.AddRange(items.Select(d => new AutomationItem
                {
                    Description = d.Value.Message,
                    Status = 0,
                    CancelAllowance = new AutomationItemCancelAllowance
                    {
                        CancelAllowanceNumber = item.CancelAllowance[d.Key].CancelAllowanceNumber,
                        SellerId = item.CancelAllowance[d.Key].SellerId,
                    },
                }));

                ThreadPool.QueueUserWorkItem(ExceptionNotification.SendNotification,
                                                    new ExceptionInfo
                                                    {
                                                        Token = token,
                                                        ExceptionItems = items,
                                                        CancelAllowanceData = item
                                                    });
            }
            else
            {
                result.Result.value = 1;
            }

            if (models.EventItems_Allowance != null && models.EventItems_Allowance.Count() > 0)
            {
                //上傳後折讓
                automation.AddRange(models.EventItems_Allowance.Select(d => new AutomationItem
                {
                    Description = "",
                    Status = 1,
                    CancelAllowance = new AutomationItemCancelAllowance
                    {
                        CancelAllowanceNumber = d.AllowanceNumber,
                        SellerId = d.InvoiceAllowanceSeller.ReceiptNo
                    },
                }));
            }

            ApplyAllowanceCancellationCustomization(token, item, items, models.EventItems_Allowance, automation);
            result.Automation = automation.ToArray();
        }

        /// <summary>
        /// 客製化營業人（<see cref="InvoiceProcessExtensions.EnableCustomization"/>，例如 Triumph）的作廢折讓回覆調整（規格 v7 第 4.5 節）：
        /// 每筆補上 DataNumber（請求檔第10欄當次 SAP 作廢折讓單號，原樣回傳）；
        /// 成功筆另補作廢日期、OriginalReference（被作廢折讓當初之 SAP 貸項單號）、OriginalInvoiceNumber（每張原發票一個）與 SapBilling（同 DataNumber）；
        /// 失敗筆的 SAP 四欄留空；並依請求檔順序排列。
        /// 非客製化營業人完全不調整：先列失敗、再列成功，欄位維持原樣。
        /// </summary>
        /// <param name="failures">失敗筆，key 為請求檔中的索引；<paramref name="automation"/> 前 <c>failures.Count</c> 筆即依此列舉順序加入。</param>
        /// <param name="succeeded">成功筆的折讓單（含重複作廢而略過者）；<paramref name="automation"/> 接在失敗筆之後，依此順序加入。</param>
        private static void ApplyAllowanceCancellationCustomization(OrganizationToken token, CancelAllowanceRoot request, Dictionary<int, Exception> failures, IList<InvoiceAllowance>? succeeded, List<AutomationItem> automation)
        {
            if (token.Company?.EnableCustomization() != true || request?.CancelAllowance == null)
            {
                return;
            }

            // 成功筆以折讓證明單號碼對回請求檔中尚未對應的索引
            var pending = Enumerable.Range(0, request.CancelAllowance.Length)
                .Where(index => !failures.ContainsKey(index))
                .ToList();

            var failedKeys = failures.Keys.ToList();
            var ordered = automation.Select((entry, position) =>
            {
                int index;
                var data = entry.CancelAllowance;
                if (position < failedKeys.Count)
                {
                    index = failedKeys[position];
                    data.DataNumber = request.CancelAllowance[index].OrderNo;
                }
                else
                {
                    var source = succeeded![position - failedKeys.Count];
                    int found = pending.FindIndex(i => request.CancelAllowance[i].CancelAllowanceNumber == source.AllowanceNumber);
                    if (found < 0)
                    {
                        return (index: int.MaxValue, position, entry);
                    }
                    index = pending[found];
                    pending.RemoveAt(found);

                    var cancelDate = source.InvoiceAllowanceCancellation?.CancelDate;
                    data.DataNumber = request.CancelAllowance[index].OrderNo;
                    data.CancelDate = cancelDate.HasValue ? String.Format("{0:yyyy/MM/dd}", cancelDate) : null;
                    // 折讓開立時沒有留下 SAP 貸項單號者，輸出空標籤
                    data.OriginalReference = source.OrderNo ?? "";
                    data.OriginalInvoiceNumber = source.InvoiceAllowanceDetails
                        .OrderBy(d => d.No)
                        .Select(d => d.InvoiceNo)
                        .Where(no => !String.IsNullOrEmpty(no))
                        .Distinct()
                        .ToArray();
                    data.SapBilling = data.DataNumber;
                }
                return (index, position, entry);
            })
            .OrderBy(t => t.index)
            .ThenBy(t => t.position)
            .Select(t => t.entry)
            .ToList();

            automation.Clear();
            automation.AddRange(ordered);
        }

        public static void UploadInvoiceAutoTrackNo(this InvoiceManagerV2 models, InvoiceRoot invoice, Root result, OrganizationToken token)
        {
            UploadInvoice(models, invoice, result, token, UploadInvoiceAutoTrackNoCore);
        }
        private static void UploadInvoice(this InvoiceManagerV2 models, InvoiceRoot invoice, Root result, OrganizationToken token, Action<InvoiceManagerV2, Root, OrganizationToken, InvoiceRoot> proc)
        {
            try
            {
                if (token != null)
                {
                    proc(models, result, token, invoice);
                }
                else
                {
                    result.Result.message = "營業人憑證資料驗證不符!!";
                }

                //EIVONotificationFactory.Notify();

            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                result.Result.message = ex.GetBaseException().Message;
            }
        }

        private static void ReviseInvoiceCore(this InvoiceManagerV2 models, Root result, OrganizationToken token, InvoiceRoot invoice)
        {
            List<AutomationItem> automation = new List<AutomationItem>();
            var items = models.ReviseInvoice(invoice, token);

            if (items.Count > 0)
            {
                result.Response = new RootResponse
                {
                    InvoiceNo =
                    items.Select(d => new RootResponseInvoiceNo
                    {
                        Value = invoice.Invoice[d.Key].InvoiceNumber,
                        Description = d.Value.Message,
                        ItemIndexSpecified = true,
                        ItemIndex = d.Key
                    }).ToArray()
                };

                //失敗Response
                automation.AddRange(items.Select(d => new AutomationItem
                {
                    Description = d.Value.Message,
                    Status = 0,
                    Invoice = new AutomationItemInvoice
                    {
                        InvoiceNumber = invoice.Invoice[d.Key].InvoiceNumber,
                        SellerId = invoice.Invoice[d.Key].SellerId
                    }
                }));

                ThreadPool.QueueUserWorkItem(ExceptionNotification.SendNotification,
                    new ExceptionInfo
                    {
                        Token = token,
                        ExceptionItems = items,
                        InvoiceData = invoice
                    });
            }
            else
            {
                result.Result.value = 1;
            }

            //成功Response
            if (models.EventItems != null && models.EventItems.Count > 0)
            {
                if (token.Company.OrganizationStatus.DownloadDataNumber == true)
                {
                    automation.AddRange(models.EventItems.Select(i => new AutomationItem
                    {
                        Description = "",
                        Status = 1,
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = i.InvoiceSeller.ReceiptNo,
                            InvoiceNumber = i.TrackCode + i.No,
                            EncData = i.BuildEncryptedData(),
                            InvoiceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewInvoice}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                            InvoicePdf = $"{ModelExtension.Properties.AppSettings.Default.InvoicePdfUrl}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}"
                        },
                    }));
                }
                else
                {
                    automation.AddRange(models.EventItems.Select(i => new AutomationItem
                    {
                        Description = "",
                        Status = 1,
                        Invoice = new AutomationItemInvoice
                        {
                            SellerId = i.InvoiceSeller.ReceiptNo,
                            InvoiceNumber = i.TrackCode + i.No,
                            EncData = i.BuildEncryptedData(),
                            InvoiceUrl = $"{ModelExtension.Properties.AppSettings.Default.ReviewInvoice}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                            InvoicePdf = $"{ModelExtension.Properties.AppSettings.Default.InvoicePdfUrl}?keyID={HttpUtility.UrlEncode(i.InvoiceID.EncryptKey())}",
                        }
                    }));
                }
            }

            result.Automation = automation.ToArray();

        }


        public static void UploadInvoice(this InvoiceManagerV2 models, InvoiceRoot invoice, Root result, OrganizationToken token)
        {
            UploadInvoice(models, invoice, result, token, UploadInvoiceCore);
        }

        public static void ReviseInvoice(this InvoiceManagerV2 models, InvoiceRoot invoice, Root result, OrganizationToken token)
        {
            UploadInvoice(models, invoice, result, token, ReviseInvoiceCore);
        }

    }
}
