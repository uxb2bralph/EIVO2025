using ModelCore.DataEntity;
using ModelCore.InvoiceManagement;
using ModelCore.Locale;
using ModelCore.Models;
using ModelCore.Helper;
using ModelCore.Security;
using CommonLib.Utility;
using ModelCore.InvoiceManagement.InvoiceProcess;
using InvoiceClient.Agent.TurnkeyProcess;
using CommonLib.Core.Utility;
using EIVOConsole.Properties;

namespace EIVOConsole
{
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            FileLogger.Logger.OutputWriter = Console.Out;
            Logger.Info($"EIVOConsole starts at {DateTime.Now}");

            ApplicationConfiguration.Initialize();

            Start(args);
        }

        static void Start(String[] args)
        {
            if (args.Length > 0)
            {
                switch (args[0].ToLower())
                {
                    case "001":
                        ProcessVacantInvoiceNo(args.Length > 2 ? args[1] : null, args.Length > 2 ? args[2] : null, args.Length > 3 ? args[3] : null);
                        break;

                    case "settings":
                        EIVOConsole.Properties.AppSettings.Default.Save();
                        CommonLib.Core.Properties.AppSettings.Default.Save();
                        CommonLib.Logger.Properties.AppSettings.Default.Save();
                        ModelCore.Properties.AppSettings.Default.Save();
                        ModelExtension.Properties.AppSettings.Default.Save();
                        JobHelper.Properties.AppSettings.Default.Save();
                        InvoiceClient.Properties.AppSettings.Default.Save();
                        InvoiceClient.Agent.TurnkeyProcess.TurnkeyProcessResultSettings.Default.Save();
                        ProcessorUnit.Properties.AppSettings.Default.Save();
                        Console.WriteLine(InvoiceClient.Properties.AppSettings.AllSettings.JsonStringify());
                        break; // Placeholder for future functionality

                    case "pu":
                        ProcessorUnit.Program.Main(args.Skip(1).ToArray());
                        break; // Placeholder for future functionality

                    case "pwd":
                        MigrateLegacyPassword(args.Length > 1 && args[1].Equals("run", StringComparison.OrdinalIgnoreCase));
                        break;

                    default:
                        Console.WriteLine(@"
Use command:
    001    執行前期空白發票號結算
    settings    顯示目前設定值
    pu    執行 ProcessorUnit
    pwd    統計尚未轉換的舊密碼（不寫入）
    pwd run    將舊密碼批次轉為加鹽雜湊並清除可逆欄位
");
                        break;
                }
            }
            else
            {
                //System.Diagnostics.Debugger.Launch();
                Application.Run(new MyApplicationContext(() =>
                {
                    //Console.WriteLine("Hello, World!");
                    EIVOTurnkeyFactory.Notify();
                    EIVONotificationFactory.Notify();
                    JobHelper.Tasks.CheckTurnkeyLog.Notify();
                    TurnkeyProcessTransferManager manager = new TurnkeyProcessTransferManager();
                }));
            }
        }

        private static void MigrateLegacyPassword(bool apply)
        {
            using var db = new ApplicationDbContext();
            var result = LegacyPasswordMigrator.Run(db, apply);

            Console.WriteLine(apply ? "舊密碼轉換完成" : "舊密碼統計（未寫入）");
            Console.WriteLine($"  轉為加鹽雜湊：{result.Converted}");
            Console.WriteLine($"  僅清除可逆欄位：{result.ClearedOnly}");
            Console.WriteLine($"  處理期間已變更而略過：{result.Conflicts}");
            Console.WriteLine($"  兩欄密碼不同（以 Password2 為準）：{result.MismatchedUids.Count}  UID: {String.Join(",", result.MismatchedUids)}");
            Console.WriteLine($"  無法辨識、需重設密碼：{result.UnresolvedUids.Count}  UID: {String.Join(",", result.UnresolvedUids)}");
        }

        private static void ProcessVacantInvoiceNo(string? strYear,string? strPeriod,string? strSellerId)
        {
            DateTime calcPeriod = DateTime.Today.AddMonths(-2);
            int year = calcPeriod.Year;
            int period = (calcPeriod.Month + 1) / 2;
            int? sellerID = null;

            if (int.TryParse(strYear, out int v))
            {
                year = v;
            }
            if (int.TryParse(strPeriod, out v))
            {
                period = v;
            }

            if (int.TryParse(strSellerId, out v))
            {
                sellerID = v;
            }

            void SaveE0402(InvoiceTrackCodeAssignment assignment)
            {
                if(AppSettings.Default.ExclusiveE0402?.Contains(assignment.Seller.ReceiptNo) == true)
                {
                    return;
                }

                if (assignment.Seller.OrganizationExtension?.AutoBlankTrackEmittance == false)
                {
                    return;
                }

                if (assignment.UnassignedInvoiceNo.Any())
                {
                    E0402Handler.WriteToTurnkey(assignment.CreateE0402());
                }
            }

            using (TrackNoIntervalManager models = new TrackNoIntervalManager())
            {
                foreach(var assignment in models.SettleUnassignedInvoiceNOPeriodically(year, period, sellerID))
                {
                    SaveE0402(assignment);
                }

                if (sellerID.HasValue)
                {
                    foreach (var item in models.GetTable<InvoiceIssuerAgent>().Where(r => r.AgentID == sellerID))
                    {
                        foreach(var assignment in models.SettleUnassignedInvoiceNOPeriodically(year, period, item.IssuerID))
                        {
                            SaveE0402(assignment);
                        }
                    }
                }
            }
        }

    }

    class MyApplicationContext : ApplicationContext
    {
        public MyApplicationContext(Action action)
        {
            if (action != null)
            {
                action();
            }
        }
    }
}