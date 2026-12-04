using CommonLib.Core.Utility;
using CommonLib.Utility;
using InvoiceClient.Agent;
using InvoiceClient.Agent.POSHelper;
using InvoiceClient.Helper;
using InvoiceClient.Properties;
using InvoiceClient.TransferManagement;
using ModelCore.Resource;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Configuration.Install;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using static System.Windows.Forms.AxHost;

namespace InvoiceClient
{
    static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            // .NET Core/5+ 預設不含 Big5 等 code page 編碼，需先註冊 provider，
            // 否則 Encoding.GetEncoding("Big5") 會丟 ArgumentException。
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

            /// SSL憑證信任設定(僅影響 HttpWebRequest 等舊式連線；HttpClient 由 HttpClientHelper 處理)
            if (Settings.Default.TrustAllServerCertificates)
            {
                System.Net.ServicePointManager.ServerCertificateValidationCallback = (s, certificate, chain, sslPolicyErrors) => true;
            }
            // 使用系統預設協定，不可硬帶 Tls13：
            // 在 Schannel 不支援 TLS 1.3 的系統上會導致交握失敗 SEC_E_ALGORITHM_MISMATCH (0x80090331)。
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;


            if (!String.IsNullOrEmpty(Settings.Default.AppCulture))
            {
                Thread.CurrentThread.CurrentUICulture = MessageResources.Culture = System.Globalization.CultureInfo.GetCultureInfo(Settings.Default.AppCulture);
            }

            if (Settings.Default.ClearTxnPath)
            {
                ClearDirectory(Settings.Default.InvoiceTxnPath[0]);

                if (AppSettings.Default.InvoiceTxnPath?.Length > 0)
                {
                    foreach (var item in AppSettings.Default.InvoiceTxnPath)
                    {
                        ClearDirectory(item);
                    }
                }
            }

            int idx = Array.IndexOf(args, "-k");
            if (idx > -1 && args.Length > idx + 1)
            {
                AppSigner.ResetCertificate(args[idx + 1]);
            }

            if (Environment.UserInteractive)
            {
                if (AppSigner.SignerCertificate == null)
                {
                    if (String.IsNullOrEmpty(Settings.Default.ActivationKey))
                    {
                        if (!InitializeActivation())
                        {
                            MessageBox.Show("Could not create identification!!", "Activation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            Application.Exit();
                            return;
                        }
                    }
                    else
                    {
                        MessageBox.Show("Invalid Signer Certificate !!", "Activation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        Application.Exit();
                        return;
                    }
                }
            }

            if (Environment.UserInteractive /*|| Debugger.IsAttached*/
                && AppSettings.Default.UseMainForm
                && AppSettings.Default.InvoiceTxnPath?.Length == 1)
            {
                Application.EnableVisualStyles();
                //Application.SetCompatibleTextRenderingDefault(false);

                var form = new MainForm
                {
                    //WindowState = FormWindowState.Minimized,
                    //ShowInTaskbar = false
                };
                if(!POSReady.Settings.UserClose)
                {
                    form.WindowState = FormWindowState.Minimized;
                    form.ShowInTaskbar = false;
                }
                Application.Run(form);
            }
            else
            {
                if (AppSigner.SignerCertificate == null)
                {
                    Logger.Error("Signer Certificate not ready, Please Check...");
                    Application.Exit();
                    return;
                }

                if (ServiceController.GetServices().Where(s => s.ServiceName == Settings.Default.ServiceName).Any())
                {
                    ServiceBase[] services =
                    {
                        new InvoiceClientService()
                    };
                    ServiceBase.Run(services);
                }
                else
                {
                    Application.Run(new MyApplicationContext(() => 
                    {
                        if (AppSettings.Default.InvoiceTxnPath?.Length > 0)
                        {
                            foreach (var item in AppSettings.Default.InvoiceTxnPath)
                            {
                                InvoiceClientTransferManager.StartUp(item);
                            }
                        }
                        else
                        {
                            InvoiceClientTransferManager.StartUp(Settings.Default.InvoiceTxnPath[0]);
                        }
                    }));
                }
            }
            
        }

        class MyApplicationContext : ApplicationContext
        {
            public MyApplicationContext(Action action)
            {
                if(action != null)
                {
                    action();
                }
            }
        }

        internal static bool InitializeActivation()
        {
            String actKey = Microsoft.VisualBasic.Interaction.InputBox("New input identification code:", "Enable the system");
            if (!String.IsNullOrEmpty(actKey) && InvoiceClient.Helper.AppSigner.ResetCertificate(actKey))
            {
                InvoiceClient.Helper.AppSigner.InstallRootCA();
                MessageBox.Show("New input identification code!!", "Enable the system", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }
            return false;
        }

        internal static void Install(bool undo, string[] args)
        {
            try
            {
                if (undo)
                {
                    String batFile = Path.Combine(Logger.LogPath, "removeService.bat");
                    var cmd = $"sc delete \"{AppSettings.Default.ServiceName}\"";
                    File.WriteAllText(batFile, cmd);
                    String arguments = $"-Command \"Start-Process cmd -ArgumentList '/c {batFile}' -Verb runAs\"";
                    System.Diagnostics.Process.Start("Powershell.exe", arguments)?.WaitForExit(3000);
                    AppSettings.Default.InstalledService = false;
                    AppSettings.Default.Save();
                    MessageBox.Show("服務已移除!!", "服務設定", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    String batFile = Path.Combine(Logger.LogPath, "installService.bat");
                    var cmd = $"sc create \"{Settings.Default.ServiceName}\" binPath=\"{Process.GetCurrentProcess()?.MainModule?.FileName}\" start=auto";
                    File.WriteAllText(batFile, cmd);
                    String arguments = $"-Command \"Start-Process cmd -ArgumentList '/c {batFile}' -Verb runAs\"";
                    System.Diagnostics.Process.Start("Powershell.exe", arguments)?.WaitForExit(3000);
                    AppSettings.Default.InstalledService = true;
                    AppSettings.Default.Save();
                    MessageBox.Show("服務安裝成功!!", "服務設定", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                MessageBox.Show("服務安裝失敗:\r\n" + ex.Message, "服務設定", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        //internal static void Install(bool undo, string[] args)
        //{
        //    try
        //    {
        //        using (Installer inst = new Installer())
        //        {
        //            IDictionary state = new Hashtable();
        //            try
        //            {
        //                if (undo)
        //                {
        //                    inst.Uninstall(state);
        //                    AppSettings.Default.InstalledService = false;
        //                    AppSettings.Default.Save();
        //                    MessageBox.Show("服務已移除!!", "服務設定", MessageBoxButtons.OK, MessageBoxIcon.Information);
        //                }
        //                else
        //                {
        //                    inst.Install(state);
        //                    inst.Commit(state);
        //                    AppSettings.Default.InstalledService = false;
        //                    AppSettings.Default.Save();
        //                    MessageBox.Show("服務安裝成功!!", "服務設定", MessageBoxButtons.OK, MessageBoxIcon.Information);
        //                }
        //            }
        //            catch
        //            {
        //                try
        //                {
        //                    inst.Rollback(state);
        //                }
        //                catch
        //                {
        //                }
        //                throw;
        //            }
        //        }
        //    }
        //    catch (Exception ex)
        //    {
        //        Logger.Error(ex);
        //        MessageBox.Show("服務安裝失敗:\r\n" + ex.Message, "服務設定", MessageBoxButtons.OK, MessageBoxIcon.Error);
        //    }
        //}

        static void ClearDirectory(String path)
        {
            path.CheckStoredPath();
            foreach (var item in Directory.GetDirectories(path))
            {
                try
                {
                    Directory.Delete(item, true);
                }
                catch(Exception ex)
                {
                    Console.WriteLine(ex.Message);
                }
            }
        }
    }
}
