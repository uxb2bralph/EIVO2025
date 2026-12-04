using System.Threading.Channels;
using ModelCore.DataEntity;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 稽核紀錄的記憶體佇列：請求執行緒只負責排入，由 <see cref="AuditLogWriterService"/> 批次寫入資料庫。
    /// </summary>
    public interface IAuditLogQueue
    {
        /// <summary>排入一筆操作紀錄；佇列已滿時回傳 <c>false</c>（不阻塞請求）。</summary>
        bool TryEnqueue(UserActivityLog entry);

        /// <summary>排入一筆資料異動紀錄；佇列已滿時回傳 <c>false</c>。</summary>
        bool TryEnqueue(EntityChangeLog entry);

        /// <summary>佇列內容為 <see cref="UserActivityLog"/> 或 <see cref="EntityChangeLog"/>。</summary>
        ChannelReader<object> Reader { get; }
    }

    public class AuditLogQueue : IAuditLogQueue
    {
        public const int DefaultCapacity = 10000;

        private readonly Channel<object> _queue;
        private readonly ILogger<AuditLogQueue> _logger;

        public AuditLogQueue(ILogger<AuditLogQueue> logger)
        {
            _logger = logger;
            // FullMode = DropWrite：DB 異常導致積壓時寧可丟紀錄也不拖垮前台請求，丟棄時寫檔案日誌。
            _queue = Channel.CreateBounded<object>(new BoundedChannelOptions(DefaultCapacity)
            {
                FullMode = BoundedChannelFullMode.DropWrite,
                SingleReader = true,
                SingleWriter = false,
            });
        }

        public ChannelReader<object> Reader => _queue.Reader;

        public bool TryEnqueue(UserActivityLog entry)
        {
            if (_queue.Writer.TryWrite(entry))
            {
                return true;
            }

            _logger.LogWarning("稽核佇列已滿，丟棄操作紀錄：{Category} {PID} {Method} {Url}",
                entry.Category, entry.PID, entry.HttpMethod, entry.Url);
            return false;
        }

        public bool TryEnqueue(EntityChangeLog entry)
        {
            if (_queue.Writer.TryWrite(entry))
            {
                return true;
            }

            _logger.LogWarning("稽核佇列已滿，丟棄資料異動紀錄：{Operation} {TableName} {EntityKey} UID={UID}",
                entry.Operation, entry.TableName, entry.EntityKey, entry.UID);
            return false;
        }

        public void Complete() => _queue.Writer.TryComplete();
    }
}
