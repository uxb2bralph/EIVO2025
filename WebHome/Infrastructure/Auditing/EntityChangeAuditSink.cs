using System.Globalization;
using System.Text.Json.Nodes;
using ModelCore.Auditing;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using WebHome.Helper;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 接收 <see cref="EntityChangeInterceptor"/> 擷取的資料異動，轉成 <see cref="EntityChangeLog"/> 排入稽核佇列。
    /// </summary>
    public sealed class EntityChangeAuditSink
    {
        /// <summary>HttpContext.Items 旗標：本次請求有白名單資料異動，供 <see cref="AuditActionFilter"/> 補記操作紀錄。</summary>
        public const string EntityChangedKey = "__AuditEntityChanged";

        /// <summary>
        /// HttpContext.Items 旗標：由 <see cref="AuditActionFilter"/> 設定，表示這是需稽核的 Web UI 請求。
        /// 沒有此旗標的請求（CoreWCF、[NoAudit]、[ApiController]）與系統排程的異動不記錄。
        /// </summary>
        public const string AuditEnabledKey = "__AuditEnabled";

        private const int MaxValueLength = 200;

        private readonly IAuditLogQueue _queue;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<EntityChangeAuditSink> _logger;

        public EntityChangeAuditSink(IAuditLogQueue queue, IHttpContextAccessor httpContextAccessor, ILogger<EntityChangeAuditSink> logger)
        {
            _queue = queue;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
        }

        /// <summary>
        /// 啟用資料異動稽核（應用程式啟動時呼叫一次）。
        /// </summary>
        public static void Enable(IServiceProvider services, IEnumerable<string> entityNames, int batchLimit)
        {
            var sink = ActivatorUtilities.CreateInstance<EntityChangeAuditSink>(services);
            EntityChangeInterceptor.Enable(entityNames, sink.Write, batchLimit);
        }

        /// <summary>
        /// 於 SaveChanges 成功後同步呼叫；只組裝與排入，不存取資料庫。
        /// </summary>
        public void Write(IReadOnlyList<EntityChange> changes)
        {
            try
            {
                if (!TryResolveUser(out var uid, out var correlationId))
                {
                    return;
                }
                var now = DateTime.Now;

                foreach (var change in changes)
                {
                    _queue.TryEnqueue(new EntityChangeLog
                    {
                        CorrelationId = correlationId,
                        LogTime = now,
                        UID = uid,
                        TableName = AuditSerializer.Truncate(change.TableName, 128)!,
                        EntityKey = AuditSerializer.Truncate(change.EntityKey, 256)!,
                        Operation = change.Operation.ToString(),
                        Changes = SerializeChanges(change),
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "資料異動稽核紀錄建立失敗");
            }
        }

        /// <summary>
        /// 判斷此次異動是否需要記錄，並取得歸屬的使用者。
        /// </summary>
        private bool TryResolveUser(out int? uid, out Guid? correlationId)
        {
            uid = null;
            correlationId = null;

            // 背景工作：排入時由 Web UI 請求擷取的使用者
            var scope = AuditScope.Current;
            if (scope != null)
            {
                uid = scope.UID;
                correlationId = scope.CorrelationId;
                return true;
            }

            var context = _httpContextAccessor.HttpContext;
            if (context == null || !context.Items.ContainsKey(AuditEnabledKey))
            {
                return false;
            }

            context.Items[EntityChangedKey] = true;
            correlationId = AuditTrail.GetCorrelationId(context);
            try
            {
                // 只讀 Session 快取，不在 SaveChanges 流程中再查資料庫
                uid = (context.GetCacheValue("userProfile") as UserProfileWrapper)?.Entity?.UID;
            }
            catch (Exception)
            {
            }
            return true;
        }

        private static string SerializeChanges(EntityChange change)
        {
            if (change.BatchCount.HasValue)
            {
                return new JsonObject { ["Count"] = change.BatchCount.Value }.ToJsonString();
            }

            var array = new JsonArray();
            foreach (var field in change.Fields)
            {
                var item = new JsonObject { ["Field"] = field.Name };
                var sensitive = AuditSerializer.IsSensitive(field.Name);
                if (change.Operation != 'I')
                {
                    item["Old"] = sensitive ? MaskedOrNull(field.Old) : ToNode(field.Old);
                }
                if (change.Operation != 'D')
                {
                    item["New"] = sensitive ? MaskedOrNull(field.New) : ToNode(field.New);
                }
                array.Add(item);
            }
            return array.ToJsonString(AuditSerializer.JsonOptions);
        }

        private static JsonNode? MaskedOrNull(object? value) => value == null ? null : JsonValue.Create("***");

        private static JsonNode? ToNode(object? value) => value switch
        {
            null => null,
            string s => JsonValue.Create(AuditSerializer.Truncate(s, MaxValueLength)),
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            short sh => JsonValue.Create(sh),
            byte by => JsonValue.Create(by),
            decimal d => JsonValue.Create(d),
            double db => JsonValue.Create(db),
            float f => JsonValue.Create(f),
            DateTime dt => JsonValue.Create(dt.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)),
            DateTimeOffset dto => JsonValue.Create(dto.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)),
            byte[] bytes => JsonValue.Create($"[binary {bytes.Length} bytes]"),
            _ => JsonValue.Create(AuditSerializer.Truncate(Convert.ToString(value, CultureInfo.InvariantCulture), MaxValueLength)),
        };
    }
}
