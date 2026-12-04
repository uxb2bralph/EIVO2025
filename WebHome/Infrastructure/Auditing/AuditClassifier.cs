using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 判斷一次 Action 呼叫是否需要稽核，以及屬於哪一類操作。
    /// </summary>
    /// <remarks>
    /// 需求只稽核「異動操作」，純瀏覽、查詢、列印、下載不記。WebHome 的 Action 命名相當一致
    /// （Inquire*/Show*/Get*/Load* 為查詢，Commit*/Delete*/Update*/Upload* 為異動），因此以名稱前綴判斷；
    /// 判斷錯誤的個案以 <see cref="AuditActionAttribute"/> / <see cref="NoAuditAttribute"/> 修正。
    /// </remarks>
    public static class AuditClassifier
    {
        private record Rule(string Prefix, string Category, bool AllowGet);

        // 由上而下比對，先符合者為準。AllowGet = false 的前綴常同時用於「顯示編輯畫面」(GET)，只在非 GET 時記錄。
        private static readonly Rule[] _rules =
        [
            new("Notify", AuditCategory.Notify, false),
            new("Send", AuditCategory.Notify, false),

            new("Delete", AuditCategory.Delete, true),
            new("Void", AuditCategory.Delete, true),
            new("DesireToVoid", AuditCategory.Delete, true),
            new("Cancel", AuditCategory.Delete, true),
            new("Revoke", AuditCategory.Delete, true),
            new("Remove", AuditCategory.Delete, true),

            new("CommitImport", AuditCategory.Import, false),
            new("Import", AuditCategory.Import, false),
            new("Upload", AuditCategory.Import, false),

            new("Create", AuditCategory.Create, false),
            new("Add", AuditCategory.Create, false),
            new("Apply", AuditCategory.Create, false),
            new("Issue", AuditCategory.Create, false),
            new("Allocate", AuditCategory.Create, false),
            new("Allot", AuditCategory.Create, false),
            new("Clone", AuditCategory.Create, false),

            // Commit 為新增 / 修改共用的存檔動作
            new("Commit", AuditCategory.Update, true),
            new("Update", AuditCategory.Update, false),
            new("Edit", AuditCategory.Update, false),
            new("Save", AuditCategory.Update, false),
            new("Set", AuditCategory.Update, false),
            new("Lock", AuditCategory.Update, true),
            new("Split", AuditCategory.Update, false),
            new("Activate", AuditCategory.Update, true),
            new("Deactivate", AuditCategory.Update, true),
            new("Enable", AuditCategory.Update, true),
            new("Disable", AuditCategory.Update, true),
            new("Reset", AuditCategory.Update, false),
            new("Transfer", AuditCategory.Update, false),
            new("Process", AuditCategory.Update, false),
            new("Match", AuditCategory.Update, false),
            new("Clear", AuditCategory.Update, false),
            new("Move", AuditCategory.Update, false),
            new("Arrange", AuditCategory.Update, false),
            new("Authorize", AuditCategory.Update, false),
            new("Convert", AuditCategory.Update, false),
        ];

        // 名稱符合前綴但實為查詢 / 預覽 / 匯出者
        private static readonly string[] _readOnlyMarkers = ["Preview", "Sample", "Xlsx", "Excel", "PDF", "Download"];

        /// <summary>
        /// 取得實際的 Action 名稱：經由 <c>HandleUnknownAction</c>（舊式 <c>{controller}/{*actionName}</c>、<c>*.ashx</c> 路由）
        /// 進來的請求以 route value <c>actionName</c> 為準。
        /// </summary>
        public static string? ResolveActionName(ActionContext context)
        {
            var action = context.RouteData.Values["action"]?.ToString();
            var actionName = context.RouteData.Values["actionName"]?.ToString();
            return String.IsNullOrEmpty(actionName) ? action : actionName;
        }

        /// <summary>
        /// 是否完全排除稽核（<see cref="NoAuditAttribute"/> 或 <c>[ApiController]</c>）：
        /// 排除者即使異動了資料，<see cref="AuditActionFilter"/> 也不補記操作紀錄。
        /// </summary>
        public static bool IsExcluded(ActionExecutingContext context)
        {
            return context.ActionDescriptor.EndpointMetadata.OfType<NoAuditAttribute>().Any()
                || (context.ActionDescriptor is ControllerActionDescriptor descriptor
                    && descriptor.ControllerTypeInfo.IsDefined(typeof(ApiControllerAttribute), true));
        }

        /// <summary>
        /// 回傳稽核分類；回傳 <c>null</c> 表示此次呼叫不需稽核。
        /// </summary>
        public static string? Classify(ActionExecutingContext context, AuditActionAttribute? auditAction)
        {
            var metadata = context.ActionDescriptor.EndpointMetadata;
            if (metadata.OfType<NoAuditAttribute>().Any())
            {
                return null;
            }

            var actionName = ResolveActionName(context);
            var isGet = HttpMethods.IsGet(context.HttpContext.Request.Method) || HttpMethods.IsHead(context.HttpContext.Request.Method);

            if (auditAction != null)
            {
                return auditAction.Category ?? MatchRule(actionName, isGet, ignoreMethod: true) ?? AuditCategory.Operation;
            }

            // 系統對系統的 API（[ApiController]）不屬於 Web UI 操作
            if (context.ActionDescriptor is ControllerActionDescriptor descriptor
                && descriptor.ControllerTypeInfo.IsDefined(typeof(ApiControllerAttribute), true))
            {
                return null;
            }

            return MatchRule(actionName, isGet, ignoreMethod: false);
        }

        private static string? MatchRule(string? actionName, bool isGet, bool ignoreMethod)
        {
            if (String.IsNullOrEmpty(actionName))
            {
                return null;
            }

            // HandleUnknownAction 的 actionName 可能含路徑，取最後一段
            var name = actionName.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? actionName;

            if (_readOnlyMarkers.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            // 名稱含 Notice 的（IssueInvoiceNoticeAsync 等）為通知
            if (name.Contains("Notice", StringComparison.OrdinalIgnoreCase) && !isGet)
            {
                return AuditCategory.Notify;
            }

            foreach (var rule in _rules)
            {
                if (name.StartsWith(rule.Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return ignoreMethod || rule.AllowGet || !isGet ? rule.Category : null;
                }
            }

            return null;
        }
    }
}
