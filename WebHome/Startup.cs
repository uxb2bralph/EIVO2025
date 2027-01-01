using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.Razor.RuntimeCompilation;

using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using CoreWCF;
using CoreWCF.Configuration;

using ModelCore.DataEntity;
using WebHome.Controllers.Filters;
using WebHome.Infrastructure.BackgroundTasks;
using WebHome.Infrastructure.Auditing;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging;
using WebHome.Helper;
using CommonLib.Core.Utility;
using System.IO;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using WebHome.Properties;
using CoreWCF.Description;
using WebHome.Published;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.OpenApi; // added for Swagger/OpenAPI

namespace WebHome
{
    public class Startup
    {
        public static IServiceProvider? ServiceProvider { get; private set; }
        //public static IConfigurationSection? Properties { get; private set; }
        public static IWebHostEnvironment? Environment { get; private set; }
        public static  IConfiguration? GlobalConfiguration { get; private set; }

        public static String MapPath(String path, bool isStatic = true)
        {
            return isStatic
                ? Path.Combine(Environment?.WebRootPath ?? "", path.Replace("~/", "")
                    .TrimStart('/').Replace('/', Path.DirectorySeparatorChar))
                : Path.Combine(Environment?.ContentRootPath ?? "", path.Replace("~/", "")
                    .TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        }

        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
            GlobalConfiguration = configuration;
            //Properties = Configuration.GetSection("WebHome");
        }

        public IConfiguration Configuration { get; }

        // This method gets called by the runtime. Use this method to add services to the container.
        public void ConfigureServices(IServiceCollection services)
        {
            //var webHome = Configuration.GetSection("WebHome");

            //services.AddControllersWithViews();
            services.AddMemoryCache();

            // 註冊 CORS
            services.AddCors(options =>
            {
                options.AddPolicy("AllowMyClient", policy =>
                {
                    policy.WithOrigins(AppSettings.Default.AllowCORS) // 允許的來源
                          .AllowAnyHeader()                  // 允許所有 headers
                          .AllowAnyMethod();                 // 允許 GET, POST, PUT, DELETE
                });

                // 如果要允許全部來源 (僅限測試用，不建議正式環境)
                //options.AddPolicy("AllowAll", policy =>
                //{
                //    policy.AllowAnyOrigin()
                //          .AllowAnyHeader()
                //          .AllowAnyMethod();
                //});
            });

            services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromMinutes(WebHome.Properties.AppSettings.Default.SessionTimeoutInMinutes);
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
            });

            // 使用者操作稽核軌跡：佇列 + 背景批次寫入 dbo.UserActivityLog
            services.AddAuditTrail();

            // 位於反向代理之後：以 X-Forwarded-For 還原用戶端 IP（稽核紀錄 ClientIP）
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
                var knownProxies = AppSettings.Default.KnownProxies;
                if (knownProxies?.Length > 0)
                {
                    foreach (var proxy in knownProxies)
                    {
                        if (System.Net.IPAddress.TryParse(proxy, out var address))
                        {
                            options.KnownProxies.Add(address);
                        }
                    }
                }

                // 未設定時只信任本機的代理，否則用戶端可自訂來源 IP 繞過登入限流
                if (options.KnownProxies.Count == 0)
                {
                    options.KnownProxies.Add(System.Net.IPAddress.Loopback);
                    options.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
                }
            });

            services.AddMvc(config =>
            {
                config.Filters.Add<AuditActionFilter>();
                config.Filters.Add(new SampleResultFilter());
                config.Filters.Add(new ExceptionFilter());
            }).ConfigureApiBehaviorOptions(options =>
            {
                options.SuppressMapClientErrors = true;
                options.SuppressModelStateInvalidFilter = true;
            })
            .AddRazorRuntimeCompilation();

            // Add Swagger/OpenAPI support
            services.AddEndpointsApiExplorer();
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "WebHome API",
                    Version = "v1",
                    Description = "Swagger for WebHome project"
                });
            });

            //services.AddDbContext<BFDataContext>(options =>
            //    {
            //        options
            //            .UseLazyLoadingProxies()
            //            .UseSqlServer(Configuration.GetConnectionString("BFDbConnection"),
            //                 sqlOptions => sqlOptions.CommandTimeout((int)TimeSpan.FromMinutes(30).TotalSeconds));
            //    });

            //從組態讀取登入逾時設定
            //註冊 CookieAuthentication，Scheme必填
            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(option =>
            {
                //或許要從組態檔讀取，自己斟酌決定
                option.LoginPath = new PathString(WebHome.Properties.AppSettings.Default.LoginUrl);//登入頁
                option.LogoutPath = new PathString(WebHome.Properties.AppSettings.Default.LogoutUrl);//登出Action
                //用戶頁面停留太久，登入逾期，或Controller的Action裡用戶登入時，也可以設定↓
                option.ExpireTimeSpan = TimeSpan.FromMinutes(WebHome.Properties.AppSettings.Default.LoginExpireMinutes);//沒給預設14天
                //↓資安建議false，白箱弱掃軟體會要求cookie不能延展效期，這時設false變成絕對逾期時間
                //↓如果你的客戶反應明明一直在使用系統卻容易被自動登出的話，你再設為true(然後弱掃policy請客戶略過此項檢查) 
                option.SlidingExpiration = true;
                // 密碼變更或帳號停用後，先前簽發的登入 Cookie 立即失效
                option.Events.OnValidatePrincipal = LoginExtension.ValidatePrincipalAsync;
            });

            services.AddControllersWithViews(options => {
                //↓和CSRF資安有關，這裡就加入全域驗證範圍Filter的話，待會Controller就不必再加上[AutoValidateAntiforgeryToken]屬性
                //options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());

                //[FromJsonOrForm]：依 Content-Type 在 Body(JSON) 與 form/query 之間切換
                options.ModelBinderProviders.Insert(0, new JsonOrFormModelBinderProvider());
            });

            // 明確註冊 IHtmlHelper<dynamic>
            services.AddTransient<IHtmlHelper<dynamic>, HtmlHelper<dynamic>>();

            services.AddScoped<IViewRenderService, ViewRenderService>();

            // 背景工作佇列 + IHostedService，取代 View/Controller 內的 ProcessRequest.Run
            services.AddBackgroundTaskQueue();

            // 郵件佇列派工：週期性觸發 ModelExtension 的 InvoiceHandler.MailDispatcher，
            // 讓 logs\MailQueue 的 *.json 被搬到 MailReady 並 POST 到 Notification 端點寄送。
            // 原本只有 EIVOConsole 會啟動派工；WebHome 單獨執行時必須由本服務接手，
            // 否則「重送開立/作廢通知」只寫檔、永遠不會真正寄送。
            services.AddHostedService<MailQueueDispatcherService>();

            // 發票 / 折讓跨實例匯出匯入（IPortableDataServiceFactory；DbContext 由呼叫端自建）
            ModelCore.Portable.PortableServiceCollectionExtensions.AddPortableDataServices(services);

            services.AddSingleton<IActionContextAccessor, ActionContextAccessor>();
            services.AddHttpClient();

            services.AddHttpContextAccessor(); // 註冊 IHttpContextAccessor

            // 添加 CoreWCF 服務
            services.AddServiceModelServices();
            services.AddServiceModelMetadata();
            services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();

            // 錯誤示範：僅註冊接口
            //services.AddSingleton<IShipperAsnService, ShipperAsnService>();

            // 正確做法：同時註冊實現類
            services.AddSingleton<eInvoiceService>(); // 必須註冊具體類
            //services.AddSingleton<IShipperAsnService>(provider =>
            //    provider.GetRequiredService<ShipperAsnService>()); // 可選（若需接口解析）
        }

        // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env, ILoggerFactory loggerFactory)
        {
            // 須在其他 middleware 之前，後續取得的 RemoteIpAddress 才是用戶端 IP
            app.UseForwardedHeaders();

            if (env.IsDevelopment())
            {
                // Enable Swagger middleware
                app.UseSwagger();
                app.UseSwaggerUI(c =>
                {
                    c.SwaggerEndpoint("/swagger/v1/swagger.json", "WebHome API V1");
                    c.RoutePrefix = "swagger"; // serve at /swagger
                });

                app.UseDeveloperExceptionPage();
            }
            else
            {
                //app.UseExceptionHandler("/Home/Error");
                app.UseDeveloperExceptionPage();
                app.UseHsts();
            }

            // 使用 CORS
            // ✅ 若要限制指定來源
            app.UseCors("AllowMyClient");

            // ❌ 或允許所有來源 (不建議正式環境)
            //app.UseCors("AllowAll");

            app.UseStaticFiles();

            app.UseRouting();
            //app.UseAuthorization();
            //留意寫Code順序，先執行驗證...
            app.UseAuthentication();
            app.UseAuthorization();//Controller、Action才能加上 [Authorize] 屬性
            app.UseSession();

            app.Use(next =>
                context =>
                {
                    context.Request.EnableBuffering();
                    return next(context);
                });

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllerRoute(
                    name: "ashx",
                    pattern: "{controllerName}/{actionName}.ashx",
                    defaults: new { controller = "AshxHelper", action = "HandleUnknownAction" });

                //endpoints.MapControllerRoute(
                //    name: "OfficialActionName",
                //    pattern: "Official/{*actionName}",
                //    defaults: new { controller = "MainActivity", action = "HandleUnknownAction" });

                endpoints.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Home}/{action=Index}/{id?}");

                endpoints.MapControllerRoute(
                    name: "actionName",
                    pattern: "{controller}/{*actionName}",
                    defaults: new { action = "HandleUnknownAction" });

            });

            // 配置 CoreWCF 端點
            app.UseServiceModel(builder =>
            {
                builder.AddService<eInvoiceService>(serviceOptions => 
                {
                    serviceOptions.DebugBehavior.IncludeExceptionDetailInFaults = true;
                });
                builder.AddServiceEndpoint<eInvoiceService>(
                    typeof(eInvoiceService),
                    new BasicHttpBinding(),
                    "/Published/eInvoiceService.asmx"
                );
            });

            // 啟用 WSDL 元數據
            var serviceMetadataBehavior = app.ApplicationServices.GetRequiredService<CoreWCF.Description.ServiceMetadataBehavior>();
            serviceMetadataBehavior.HttpGetEnabled = true;

            _ = new CommonLib.Core.Startup(Configuration, app.ApplicationServices);

            //call ConfigureLogger in a centralized place in the code
            ApplicationLogging.ConfigureLogger(loggerFactory);
            //set it as the primary LoggerFactory to use everywhere
            ApplicationLogging.LoggerFactory = loggerFactory;
            Environment = env;

            // expose root IServiceProvider so non-DI-aware static helpers can resolve services when necessary
            ServiceProvider = app.ApplicationServices;

            // 資料異動前後值稽核（dbo.EntityChangeLog）
            EntityChangeAuditSink.Enable(app.ApplicationServices, AppSettings.Default.AuditEntityTypes, AppSettings.Default.AuditEntityBatchLimit);

            eInvoiceService.StartUp(); // 初始化eInvoiceService相關設定
        }
    }
}
