using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using WebHome.Helper;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 全域稽核 Filter：記錄使用者於 Web UI 的異動操作（誰、何時、做了什麼、帶了什麼條件、結果）。
    /// </summary>
    /// <remarks>
    /// 是否稽核由 <see cref="AuditClassifier"/> 決定；紀錄排入 <see cref="IAuditLogQueue"/> 後由背景服務寫入，
    /// 不在請求中等待資料庫。
    /// </remarks>
    public class AuditActionFilter : IAsyncActionFilter
    {
        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var auditAction = context.ActionDescriptor.EndpointMetadata.OfType<AuditActionAttribute>().FirstOrDefault();

            string? category;
            string? parameters;
            try
            {
                category = AuditClassifier.Classify(context, auditAction);
                // 在 Action 執行前取參數，保留使用者送出的原始條件
                parameters = category == null ? null : AuditSerializer.SerializeArguments(context.ActionArguments);
            }
            catch (Exception ex)
            {
                ApplicationLogging.CreateLogger<AuditActionFilter>().LogError(ex, "稽核參數擷取失敗");
                category = null;
                parameters = null;
            }

            if (AuditClassifier.IsExcluded(context))
            {
                await next();
                return;
            }

            // 標記為 Web UI 請求：EntityChangeAuditSink 只記錄有此標記的請求（及其排入的背景工作）的資料異動
            context.HttpContext.Items[EntityChangeAuditSink.AuditEnabledKey] = true;

            var stopwatch = Stopwatch.StartNew();
            var executed = await next();
            stopwatch.Stop();

            try
            {
                var http = context.HttpContext;

                if (category == null)
                {
                    // 名稱判斷不需稽核，但實際異動了白名單資料表（EntityChangeAuditSink 設定旗標）：補記操作紀錄
                    if (!http.Items.ContainsKey(EntityChangeAuditSink.EntityChangedKey))
                    {
                        return;
                    }
                    category = AuditCategory.Operation;
                    parameters = AuditSerializer.SerializeArguments(context.ActionArguments);
                }

                // Action 執行後再取使用者，涵蓋本次操作中才建立的登入狀態
                var profile = await http.GetUserAsync();

                var entry = AuditTrail.CreateEntry(http, category)
                    .WithUser(profile, http.User.FindFirst("Name")?.Value);
                entry.FunctionName = AuditSerializer.Truncate(auditAction?.FunctionName, 128);
                entry.Parameters = parameters;
                entry.DurationMs = (int)stopwatch.ElapsedMilliseconds;

                var exception = executed.ExceptionHandled ? null : executed.Exception;
                entry.ResultInfo = AuditSerializer.DescribeResult(executed.Result, out var resultFailed, out var resultMessage);
                var modelStateError = AuditSerializer.DescribeModelState(context.ModelState);

                entry.StatusCode = exception != null
                    ? StatusCodes.Status500InternalServerError
                    : (executed.Result as IStatusCodeActionResult)?.StatusCode ?? StatusCodes.Status200OK;
                entry.IsSuccess = exception == null && !resultFailed && modelStateError == null && entry.StatusCode < 400;
                entry.ErrorMessage = AuditSerializer.Truncate(exception?.Message ?? resultMessage ?? modelStateError, 2048);

                AuditTrail.Enqueue(http, entry);
            }
            catch (Exception ex)
            {
                ApplicationLogging.CreateLogger<AuditActionFilter>().LogError(ex, "稽核紀錄建立失敗");
            }
        }
    }
}
