using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;

using InvoiceClient.Properties;
using CommonLib.Core.Utility;
using CommonLib.Utility;
using ModelCore.Schema.TXN;
using InvoiceClient.Helper;
using InvoiceClient.TransferManagement;
using System.Threading.Tasks;

namespace InvoiceClient.Agent
{

    public class InvoiceServerInspector : ServerInspector
    {
        public InvoiceServerInspector()
        {

        }

        Task _invoke = null;

        public override void StartUp()
        {
            InvokeService(AcknowledgeServer);
        }

        /// <summary>
        /// 非同步工作的排程入口。
        /// 勿把 async lambda 傳給 <see cref="InvokeService(Action)"/>：那會變成 async void，
        /// Task.Run 於第一個 await 即結束，下一輪間隔從「開始」起算而可能重疊執行，
        /// 未捕捉的例外也無人接手。此多載同步等待工作完成，例外交由排程記錄後照常排下一輪。
        /// </summary>
        protected void InvokeService(Func<Task> doJobAsync)
        {
            InvokeService(() => doJobAsync().GetAwaiter().GetResult());
        }

        protected void InvokeService(Action doJob)
        {
            if (_invoke == null)
            {
                var t = Task.Run(() =>
                {
                    doJob();
                });

                t = t.ContinueWith(ts =>
                {
                    if (ts.IsFaulted)
                    {
                        Logger.Error(ts.Exception);
                    }

                    Task.Delay(Settings.Default.AutoInvServiceInterval > 0 ? Settings.Default.AutoInvServiceInterval * 60 * 1000 : 1800000).ContinueWith(ts1 =>
                    {
                        _invoke = null;
                        InvokeService(doJob);
                    });
                });

                _invoke = t;
            }
        }


        public override Type? UIConfigType
        {
            get { return typeof(InvoiceClient.MainContent.InvoiceServerConfig); }
        }

        //public List<string> ExceuteInvoiceService()
        //{
        //    List<String> pathInfo = new List<string>();
        //    this.ExecutiveService(pathInfo);
        //    return pathInfo;
        //}
    }
}
