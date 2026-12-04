using ModelCore.DataEntityWrapper;
using WebHome.Helper;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 沒有 HttpContext 的背景工作中，資料異動要歸屬的使用者與 CorrelationId。
    /// </summary>
    /// <remarks>
    /// 請求中由 <see cref="EntityChangeAuditSink"/> 直接從 HttpContext 取得使用者；背景工作（<c>EnqueueBackgroundWork</c>）
    /// 在排入時以 <see cref="Capture"/> 擷取，執行時以 <see cref="Begin"/> 還原。
    /// </remarks>
    public sealed record AuditScope(int? UID, Guid? CorrelationId)
    {
        private static readonly AsyncLocal<AuditScope?> _current = new();

        public static AuditScope? Current => _current.Value;

        /// <summary>
        /// 在請求執行緒擷取目前使用者（只讀快取，不查資料庫）；非稽核範圍的請求回傳 <c>null</c>。
        /// </summary>
        public static AuditScope? Capture(HttpContext? context)
        {
            if (context == null)
            {
                return Current;
            }

            if (!context.Items.ContainsKey(EntityChangeAuditSink.AuditEnabledKey))
            {
                return null;
            }

            try
            {
                var profile = context.GetCacheValue("userProfile") as UserProfileWrapper;
                return new AuditScope(profile?.Entity?.UID, AuditTrail.GetCorrelationId(context));
            }
            catch (Exception)
            {
                return Current;
            }
        }

        /// <summary>在目前非同步流程中套用 <paramref name="scope"/>，Dispose 時還原。</summary>
        public static IDisposable Begin(AuditScope? scope)
        {
            var previous = _current.Value;
            _current.Value = scope;
            return new Restore(previous);
        }

        private sealed class Restore(AuditScope? previous) : IDisposable
        {
            public void Dispose() => _current.Value = previous;
        }
    }
}
