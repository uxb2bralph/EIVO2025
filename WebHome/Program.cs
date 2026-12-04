using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommonLib.Core.Utility;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;
using Microsoft.AspNetCore.Mvc.Formatters;

namespace WebHome
{
    public class Program
    {
        public static void Main(string[]? args)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            CreateHostBuilder(args).Build().Run();
        }

        public static IHostBuilder CreateHostBuilder(string[]? args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                })
                .ConfigureLogging(logging =>
                {
                    // Host.CreateDefaultBuilder / ConfigureWebHostDefaults 在 Windows 上會預設掛上
                    // Windows 事件記錄 provider（Microsoft.Extensions.Logging.EventLog，來源名稱 ".NET Runtime"）。
                    // 一般使用者帳號沒有寫 Application 事件記錄的權限，就會拋出：
                    //   "Cannot open log for source '.NET Runtime'. You may not have write access." (Win32Exception 5 存取被拒)
                    // 這個例外是從 ILogger.Log() 內部拋出的，會一路冒到 Kestrel，變成整個請求 unhandled exception。
                    // ClearProviders() 必須放在 ConfigureWebHostDefaults 之後才會生效（否則預設 provider 會被重新加回來）。
                    //logging.ClearProviders();

                    // 保險措施：即使之後別處又把 EventLog provider 掛回來，也不會真的去寫事件記錄。
                    logging.AddFilter<EventLogLoggerProvider>((category, level) => false);

                    logging.AddProvider(new FileLoggerProvider());
                    logging.AddDebug();
                    logging.AddConsole();
                })
                .ConfigureServices((context, services) =>
                {
                    services.AddControllers(options =>
                    {
                        options.InputFormatters.Add(new XmlSerializerInputFormatter(options));
                        options.OutputFormatters.Add(new XmlSerializerOutputFormatter());
                        options.FormatterMappings.SetMediaTypeMappingForFormat("xml", "application/xml");
                    })
                    .AddXmlSerializerFormatters()
                    .AddXmlDataContractSerializerFormatters();
                });
    }
}
