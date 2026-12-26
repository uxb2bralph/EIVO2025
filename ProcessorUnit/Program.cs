using ProcessorUnit.AutoUpdate;
using ProcessorUnit.Execution;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.IO;
using CommonLib.Core.Utility;
using ModelCore.DataEntity;
using ModelCore.ProcessorUnitHelper;
using CommonLib.Utility;

namespace ProcessorUnit
{
    public class Program
    {
        public static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == UpdateInstaller.Command)
            {
                // 換版程式模式：從暫存目錄執行，不可載入設定或連線資料庫
                Environment.ExitCode = UpdateInstaller.Run(args);
                return;
            }

            // 換版後的首次啟動不檢查：須先回報啟動完成，否則換版程式會判定失敗而還原
            InitializeApp.StartUp(checkUpdate: !args.Contains(UpdateInstaller.StartedByInstaller));
            ConsoleKeyInfo key;
            do
            {
                key = Console.ReadKey();
            } while (key.Key != ConsoleKey.Q);
            Logger.Info("Process terminated..");
        }

        internal static void Terminate()
        {
            Process.GetCurrentProcess().Kill();
        }
    }

    public static class InitializeApp
    {

        private static void Initialize()
        {
            Console.WriteLine($"Settings:{ProcessorUnit.Properties.AppSettings.Default.JsonStringify()}");
            using (ModelSource<InvoiceItem> models = new ModelSource<InvoiceItem>())
            {
                var item = ProcessorUnit.Properties.AppSettings.Default.InstanceID.RegisterProcessorUnit(models);
                ProcessorUnit.Properties.AppSettings.Default.ProcessorID = item.ProcessorID;
                Console.WriteLine($"Instance ID:{ProcessorUnit.Properties.AppSettings.Default.InstanceID}");
                Console.WriteLine($"Processor ID:{item.ProcessorID}");
            }
        }


        public static void StartUp(bool checkUpdate = true)
        {
            FileLogger.Logger.OutputWriter = Console.Out;
            Logger.Info($"Process start at {DateTime.Now}");

            /// SSL憑證信任設定
            System.Net.ServicePointManager.ServerCertificateValidationCallback = (s, certificate, chain, sslPolicyErrors) => true;
            Thread.CurrentThread.CurrentUICulture = new System.Globalization.CultureInfo("en-US");

            // 置於處理鏈最前端：檢查更新時沒有任何處理中的工作，且不受後續處理器例外影響
            var processorStart = new AutoUpdater { };
            if (checkUpdate)
            {
                // 在連線資料庫之前檢查，初始化有問題的版本也能藉由更新修復
                processorStart.CheckOnStartup();
            }

            Initialize();
            //Process proc = Process.GetCurrentProcess();
            //proc.EnableRaisingEvents = true;
            //proc.Exited += Proc_Exited;
            //(new InvoiceExcelRequestProcessor
            //{
            //    ChainedExecutor = new InvoiceExcelRequestForCBEProcessor
            //    {
            //        ChainedExecutor = new InvoiceExcelRequestForVACProcessor
            //        {
            //            ChainedExecutor = new InvoiceExcelRequestForIssuerProcessor
            //            {
            //                ChainedExecutor = new VoidInvoiceExcelRequestProcessor
            //                {
            //                    ChainedExecutor = new AllowanceExcelRequestProcessor
            //                    {
            //                        ChainedExecutor = new VoidAllowanceExcelRequestProcessor { },
            //                    },
            //                }
            //            }
            //        }
            //    }
            //}).ReadyToGo();

            ExecutorForeverBase chainedProcessor = new InvoiceExcelRequestProcessor
            {

            };

            processorStart.ChainedExecutor = chainedProcessor;

            chainedProcessor.ChainedExecutor = new InvoiceExcelRequestForCBEProcessor
            {

            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceExcelRequestForVACProcessor
            {

            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceExcelRequestForIssuerProcessor
            {

            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceExcelRequestForIssuerA0101Processor
            {

            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidInvoiceExcelRequestProcessor
            {

            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new AllowanceExcelRequestProcessor
            {

            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new AllowanceJsonRequestProcessor
            {
            };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new FullAllowanceExcelRequestProcessor
            {
            };
            chainedProcessor = chainedProcessor.ChainedExecutor;


            chainedProcessor.ChainedExecutor = new VoidAllowanceExcelRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new ProcessExceptionNotificationProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceJsonRequestForCBEProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidInvoiceJsonRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidAllowanceJsonRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceXmlRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceXmlRequestForIssuerProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidInvoiceXmlRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new AllowanceXmlRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidAllowanceXmlRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new InvoiceMigRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidInvoiceMigRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new AllowanceMigRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new VoidAllowanceMigRequestProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new UnassignedInvoiceNOSettlementProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new DataReportProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            chainedProcessor.ChainedExecutor = new ZipInvoicePdfProcessor { };
            chainedProcessor = chainedProcessor.ChainedExecutor;

            // 通知換版程式新版已正常啟動；須在開始處理工作之前，避免處理中被判定逾時而還原
            UpdateWorkspace.MarkRunning();

            processorStart.ReadyToGo();

            //(new InvoiceExcelRequestForIssuerProcessor
            //{

            //}).ReadyToGo();

        }

        //private static void Proc_Exited(object sender, EventArgs e)
        //{
        //    ProcessorUnit.Properties.AppSettings.Default.Save();
        //}
    }
}
