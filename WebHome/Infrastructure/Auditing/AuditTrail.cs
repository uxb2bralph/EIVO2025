using WebHome.Helper;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 稽核紀錄的組裝與排入。所有方法都不會擲出例外，稽核失敗不得影響使用者操作。
    /// </summary>
    public static class AuditTrail
    {
        private const string CorrelationIdKey = "__AuditCorrelationId";

        /// <summary>
        /// 同一個請求內共用的 CorrelationId（操作紀錄與登入事件可串接）。
        /// </summary>
        public static Guid GetCorrelationId(HttpContext context)
        {
            if (context.Items.TryGetValue(CorrelationIdKey, out var value) && value is Guid id)
            {
                return id;
            }

            id = Guid.NewGuid();
            context.Items[CorrelationIdKey] = id;
            return id;
        }

        /// <summary>
        /// 依目前請求建立一筆稽核紀錄（尚未填使用者與結果）。
        /// </summary>
        public static UserActivityLog CreateEntry(HttpContext context, string category)
        {
            var request = context.Request;
            return new UserActivityLog
            {
                CorrelationId = GetCorrelationId(context),
                LogTime = DateTime.Now,
                // 已由 UseForwardedHeaders 換成反向代理轉送的用戶端 IP
                ClientIP = context.Connection.RemoteIpAddress?.ToString(),
                UserAgent = AuditSerializer.Truncate(request.Headers.UserAgent.ToString(), 512),
                HttpMethod = request.Method,
                Url = AuditSerializer.Truncate($"{request.PathBase}{request.Path}{request.QueryString}", 2048)!,
                Controller = AuditSerializer.Truncate(context.GetRouteValue("controller")?.ToString(), 128),
                Action = AuditSerializer.Truncate(context.GetRouteValue("actionName")?.ToString()
                                                  ?? context.GetRouteValue("action")?.ToString(), 256),
                Category = category,
                IsSuccess = true,
            };
        }

        /// <summary>
        /// 填入操作者資訊。
        /// </summary>
        public static UserActivityLog WithUser(this UserActivityLog entry, UserProfileWrapper? profile, string? pid = null)
        {
            entry.UID = profile?.Entity?.UID;
            entry.PID = AuditSerializer.Truncate(profile?.Entity?.PID ?? pid, 64);
            try
            {
                // 登入時已 Include UserRole → OrganizationCategory，不會觸發 Lazy Loading
                entry.RoleID = profile?.CurrentUserRole?.RoleID;
                entry.CompanyID = profile?.CurrentUserRole?.OrganizationCategory?.CompanyID;
            }
            catch (Exception)
            {
                // profile 快取跨請求保存，其 DbContext 可能已釋放；角色資訊取不到時略過
            }
            return entry;
        }

        public static void Enqueue(HttpContext context, UserActivityLog entry)
        {
            try
            {
                var queue = context.RequestServices?.GetService<IAuditLogQueue>()
                    ?? Startup.ServiceProvider?.GetService<IAuditLogQueue>();
                queue?.TryEnqueue(entry);
            }
            catch (Exception ex)
            {
                ApplicationLogging.CreateLogger(typeof(AuditTrail).FullName!).LogError(ex, "稽核紀錄排入失敗");
            }
        }

        /// <summary>
        /// 記錄登入 / 登出等安全事件。
        /// </summary>
        /// <param name="profile">已識別的使用者；登入失敗時為 <c>null</c>。</param>
        /// <param name="pid">登入失敗時使用者輸入的帳號。</param>
        /// <param name="functionName">登入方式等補充說明，例如「帳號密碼」、「憑證」。</param>
        public static void LogSecurityEvent(HttpContext? context, string category, UserProfileWrapper? profile,
            string? pid = null, string? functionName = null, string? errorMessage = null)
        {
            if (context == null)
            {
                return;
            }

            try
            {
                var entry = CreateEntry(context, category).WithUser(profile, pid);
                entry.FunctionName = AuditSerializer.Truncate(functionName, 128);
                entry.IsSuccess = category != AuditCategory.LoginFailed;
                entry.ErrorMessage = AuditSerializer.Truncate(errorMessage, 2048);
                Enqueue(context, entry);
            }
            catch (Exception ex)
            {
                ApplicationLogging.CreateLogger(typeof(AuditTrail).FullName!).LogError(ex, "安全事件稽核失敗");
            }
        }

        /// <summary>
        /// 註冊稽核佇列、寫入服務與全域 <see cref="AuditActionFilter"/> 所需的服務。
        /// </summary>
        public static IServiceCollection AddAuditTrail(this IServiceCollection services)
        {
            services.AddSingleton<IAuditLogQueue, AuditLogQueue>();
            services.AddHostedService<AuditLogWriterService>();
            services.AddScoped<AuditActionFilter>();
            return services;
        }
    }
}
