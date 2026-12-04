using ModelCore.DataEntity;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 從 <see cref="IAuditLogQueue"/> 取出稽核紀錄，批次寫入 dbo.UserActivityLog / dbo.EntityChangeLog。
    /// </summary>
    public class AuditLogWriterService : BackgroundService
    {
        private const int BatchSize = 200;

        private readonly IAuditLogQueue _queue;
        private readonly ILogger<AuditLogWriterService> _logger;

        public AuditLogWriterService(IAuditLogQueue queue, ILogger<AuditLogWriterService> logger)
        {
            _queue = queue;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var reader = _queue.Reader;
            var batch = new List<object>(BatchSize);

            try
            {
                while (await reader.WaitToReadAsync(stoppingToken))
                {
                    while (batch.Count < BatchSize && reader.TryRead(out var entry))
                    {
                        batch.Add(entry);
                    }

                    Write(batch);
                    batch.Clear();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }

            // 關機時把已排入的紀錄寫完
            while (reader.TryRead(out var entry))
            {
                batch.Add(entry);
                if (batch.Count >= BatchSize)
                {
                    Write(batch);
                    batch.Clear();
                }
            }
            Write(batch);
        }

        private void Write(List<object> batch)
        {
            if (batch.Count == 0)
            {
                return;
            }

            try
            {
                // 兩種紀錄都不在 EntityChangeInterceptor 白名單內，寫入時不會再產生異動紀錄
                using var db = new ApplicationDbContext();
                db.AddRange(batch);
                db.SaveChanges();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "稽核紀錄批次寫入失敗（{Count} 筆），改逐筆寫入", batch.Count);
                WriteOneByOne(batch);
            }
        }

        private void WriteOneByOne(List<object> batch)
        {
            foreach (var entry in batch)
            {
                try
                {
                    // 批次失敗時識別值可能已被回填，重設才能再次新增
                    switch (entry)
                    {
                        case UserActivityLog activity:
                            activity.LogID = 0;
                            break;
                        case EntityChangeLog change:
                            change.ChangeID = 0;
                            break;
                    }

                    using var db = new ApplicationDbContext();
                    db.Add(entry);
                    db.SaveChanges();
                }
                catch (Exception ex)
                {
                    switch (entry)
                    {
                        case UserActivityLog activity:
                            _logger.LogError(ex, "操作紀錄寫入失敗：{Category} {PID} {Method} {Url} {Parameters}",
                                activity.Category, activity.PID, activity.HttpMethod, activity.Url, activity.Parameters);
                            break;
                        case EntityChangeLog change:
                            _logger.LogError(ex, "資料異動紀錄寫入失敗：{Operation} {TableName} {EntityKey} UID={UID} {Changes}",
                                change.Operation, change.TableName, change.EntityKey, change.UID, change.Changes);
                            break;
                    }
                }
            }
        }
    }
}
