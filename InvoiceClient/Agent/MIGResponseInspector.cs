using CommonLib.Core.Utility;
using CommonLib.Utility;
using InvoiceClient.Agent.AckPull;
using InvoiceClient.Agent.POSHelper;
using InvoiceClient.Helper;
using InvoiceClient.Properties;
using InvoiceClient.TransferManagement;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using ModelCore.Schema.TXN;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml;

namespace InvoiceClient.Agent
{

    public class MIGResponseInspector : POSReady
    {
        public MIGResponseInspector()
        {
            Logger.Info($"Activate Inspector:{this.GetType().FullName}");
        }

        public override void StartUp()
        {
            InvokeService(ReceiveMIGAsync);
        }

        private static Naming.InvoiceProcessType[] _ActionType =
            {
                Naming.InvoiceProcessType.F0401,
                Naming.InvoiceProcessType.F0501,
                Naming.InvoiceProcessType.G0401,
                Naming.InvoiceProcessType.G0501,
                Naming.InvoiceProcessType.C0501,
                Naming.InvoiceProcessType.A0401,
                Naming.InvoiceProcessType.A0501,
                Naming.InvoiceProcessType.D0401,
                Naming.InvoiceProcessType.D0501,
                Naming.InvoiceProcessType.B0401,
                Naming.InvoiceProcessType.B0501,
            };
        private async Task ReceiveMIGAsync()
        {
            String apiUrl = $"{ServerInspector.ServiceInfo.TaskCenterUrl}/InvoiceData/RetrieveMIGResponse?keyID={HttpUtility.UrlEncode(ServerInspector.ServiceInfo.AgentToken)}";

            foreach (var processType in _ActionType)
            {
                var receiver = new AckPullReceiver<MIGResponseViewModel, MIGResponseViewModel, MIGContent>(
                    name: $"MIG {processType}",
                    apiUrl: apiUrl,
                    buildRequest: ackKeys => new MIGResponseViewModel
                    {
                        KeyID = ServerInspector.ServiceInfo.AgentToken,
                        ProcessType = processType,
                        LastReceivedKey = ackKeys,
                    },
                    itemsOf: result => result.Items,
                    keyOf: item => item.DocID,
                    store: item => StoreMIG(processType, item));

                await receiver.RunAsync();
            }
        }

        /// <summary>
        /// 將 MIG 存入 {MIGResponse}/{統編}/{yyyyMMdd}/{ProcessType}/{No}.xml（固定檔名，重送時覆寫，冪等）。
        /// 內容本身有問題（空白或非合法 XML）時交給 <see cref="QuarantineStore"/> 隔離並正常返回，讓該筆照常確認；
        /// 其他例外（IO 等）照常拋出，由 <see cref="AckPullReceiver{TRequest, TResponse, TItem}"/> 決定不確認本批。
        /// </summary>
        private void StoreMIG(Naming.InvoiceProcessType processType, MIGContent item)
        {
            XmlDocument doc = new XmlDocument();
            try
            {
                if (String.IsNullOrWhiteSpace(item.MIG))
                {
                    throw new InvalidDataException("MIG content is empty.");
                }
                doc.LoadXml(item.MIG.Replace(".0000000+08:00", ""));
            }
            catch (Exception ex) when (ex is XmlException || ex is InvalidDataException)
            {
                QuarantineStore.Save(POSReady.Settings.MIGResponse, $"{processType}", $"{item.DocID}-{item.No}", item.MIG, ex.Message);
                return;
            }

            String storePath = Path.Combine(POSReady.Settings.MIGResponse, item.ReceiptNo ?? "0000000000", $"{item.DocDate:yyyyMMdd}", $"{processType}")
                .CheckStoredPath();
            doc.SaveDocumentWithEncoding(Path.Combine(storePath, $"{(item.No ?? $"{item.DocID}").EscapeFileNameCharacter('_')}.xml"), new UTF8Encoding(false));
        }

        public override Type? UIConfigType
        {
            get { return null; }
        }

    }
}
