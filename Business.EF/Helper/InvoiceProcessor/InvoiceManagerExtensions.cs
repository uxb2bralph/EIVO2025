using CommonLib.Core.Utility;
using CommonLib.Security.UseCrypto;
using CommonLib.Utility;
using Microsoft.AspNetCore;
using ModelCore.DataEntity;
using ModelCore.Helper;
using ModelCore.InvoiceManagement;
using ModelCore.InvoiceManagement.ErrorHandle;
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

            result.Automation = automation.ToArray();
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
                        Value = item.CancelInvoice[d.Key].CancelInvoiceNumber,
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
                        CancelInvoiceNumber = item.CancelInvoice[d.Key].CancelInvoiceNumber,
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
                        SellerId = d.InvoiceSeller.ReceiptNo
                    }
                }));
            }

            result.Automation = automation.ToArray();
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

            result.Automation = automation.ToArray();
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

            result.Automation = automation.ToArray();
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
