using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ModelCore.Auditing
{
    /// <summary>單一欄位的異動。新增時 <see cref="Old"/> 為 null，刪除時 <see cref="New"/> 為 null。</summary>
    public sealed record EntityFieldChange(string Name, object? Old, object? New);

    /// <summary>
    /// 一筆實體異動。<see cref="Operation"/>：I / U / D。
    /// <see cref="BatchCount"/> 有值表示超過批次上限、只記摘要（<see cref="Fields"/> 為空）。
    /// </summary>
    public sealed record EntityChange(string TableName, string EntityKey, char Operation,
        IReadOnlyList<EntityFieldChange> Fields, int? BatchCount = null);

    /// <summary>
    /// 在 SaveChanges 時擷取白名單實體的新增 / 修改 / 刪除前後值，交給宿主應用程式（<see cref="Enable"/> 註冊的 sink）處理。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 由 <c>ApplicationDbContext.OnConfiguring</c> 一律掛上；宿主未呼叫 <see cref="Enable"/> 時不做任何事，
    /// 所以共用 ModelCore 的其他應用程式不受影響。
    /// </para>
    /// <para>
    /// 只看得到經由 ChangeTracker 的寫入；<c>ExecuteSqlRaw</c>、<c>ExecuteUpdate</c>、<c>ExecuteDelete</c>
    /// 直接下 SQL 的異動不會被記錄。SaveChanges 成功後外層交易若再 Rollback，已送出的紀錄不會撤回。
    /// </para>
    /// </remarks>
    public sealed class EntityChangeInterceptor : SaveChangesInterceptor
    {
        public static EntityChangeInterceptor Instance { get; } = new();

        private static volatile Settings? _settings;

        private sealed record Settings(HashSet<string> TrackedEntities, Action<IReadOnlyList<EntityChange>> Sink, int BatchLimit);

        private sealed class PendingChanges
        {
            public List<EntityChange> Completed { get; } = [];
            public List<EntityEntry> Added { get; } = [];
        }

        // SavingChanges 擷取、SavedChanges 送出；新增資料的識別值要存檔後才知道
        private readonly ConditionalWeakTable<DbContext, PendingChanges> _pending = new();

        private EntityChangeInterceptor()
        {
        }

        /// <summary>
        /// 啟用異動稽核。
        /// </summary>
        /// <param name="entityNames">要記錄的實體類別名稱（如 <c>UserProfile</c>）。</param>
        /// <param name="sink">接收異動的處理常式；在 SaveChanges 成功後同步呼叫，應盡快返回（例如只排入佇列）。</param>
        /// <param name="batchLimit">單次 SaveChanges 的異動筆數超過此值時，改為每個資料表 / 動作只記一筆摘要。</param>
        public static void Enable(IEnumerable<string> entityNames, Action<IReadOnlyList<EntityChange>> sink, int batchLimit = 200)
        {
            ArgumentNullException.ThrowIfNull(sink);
            var tracked = new HashSet<string>(entityNames.Where(n => !String.IsNullOrWhiteSpace(n)).Select(n => n.Trim()),
                StringComparer.OrdinalIgnoreCase);
            _settings = tracked.Count == 0 ? null : new Settings(tracked, sink, Math.Max(1, batchLimit));
        }

        public static void Disable() => _settings = null;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Capture(eventData.Context);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Capture(eventData.Context);
            return ValueTask.FromResult(result);
        }

        public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
        {
            Flush(eventData.Context);
            return result;
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            Flush(eventData.Context);
            return ValueTask.FromResult(result);
        }

        public override void SaveChangesFailed(DbContextErrorEventData eventData)
        {
            Discard(eventData.Context);
        }

        public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            Discard(eventData.Context);
            return Task.CompletedTask;
        }

        private void Capture(DbContext? context)
        {
            var settings = _settings;
            if (settings == null || context == null)
            {
                return;
            }

            try
            {
                // Entries() 會先 DetectChanges；Lazy Loading Proxy 的 Metadata.ClrType 仍是實體型別本身
                var entries = context.ChangeTracker.Entries()
                    .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                                && settings.TrackedEntities.Contains(e.Metadata.ClrType.Name))
                    .ToList();

                if (entries.Count == 0)
                {
                    return;
                }

                var pending = new PendingChanges();

                if (entries.Count > settings.BatchLimit)
                {
                    pending.Completed.AddRange(entries
                        .GroupBy(e => (Table: GetTableName(e), Operation: ToOperation(e.State)))
                        .Select(g => new EntityChange(g.Key.Table, $"(批次 {g.Count()} 筆)", g.Key.Operation, [], g.Count())));
                }
                else
                {
                    foreach (var entry in entries)
                    {
                        switch (entry.State)
                        {
                            case EntityState.Added:
                                pending.Added.Add(entry);
                                break;

                            case EntityState.Modified:
                                var modifiedProperties = entry.Properties.Where(p => p.IsModified).ToList();
                                var modified = modifiedProperties
                                    .Where(p => !ValueEquals(p.OriginalValue, p.CurrentValue))
                                    .Select(p => new EntityFieldChange(p.Metadata.Name, p.OriginalValue, p.CurrentValue))
                                    .ToList();
                                if (modified.Count == 0 && modifiedProperties.Count > 0)
                                {
                                    // Update() / Attach 後整筆標記修改：沒有原值可比對，只記新值
                                    modified = modifiedProperties
                                        .Select(p => new EntityFieldChange(p.Metadata.Name, null, p.CurrentValue))
                                        .ToList();
                                }
                                if (modified.Count > 0)
                                {
                                    pending.Completed.Add(new EntityChange(GetTableName(entry), GetKey(entry, original: true), 'U', modified));
                                }
                                break;

                            case EntityState.Deleted:
                                var deleted = entry.Properties
                                    .Where(p => p.OriginalValue != null)
                                    .Select(p => new EntityFieldChange(p.Metadata.Name, p.OriginalValue, null))
                                    .ToList();
                                pending.Completed.Add(new EntityChange(GetTableName(entry), GetKey(entry, original: true), 'D', deleted));
                                break;
                        }
                    }
                }

                if (pending.Completed.Count > 0 || pending.Added.Count > 0)
                {
                    _pending.AddOrUpdate(context, pending);
                }
            }
            catch (Exception)
            {
                // 稽核不得影響存檔
                Discard(context);
            }
        }

        private void Flush(DbContext? context)
        {
            if (context == null || !_pending.TryGetValue(context, out var pending))
            {
                return;
            }
            _pending.Remove(context);

            var settings = _settings;
            if (settings == null)
            {
                return;
            }

            try
            {
                var changes = pending.Completed;
                foreach (var entry in pending.Added)
                {
                    var added = entry.Properties
                        .Where(p => p.CurrentValue != null)
                        .Select(p => new EntityFieldChange(p.Metadata.Name, null, p.CurrentValue))
                        .ToList();
                    changes.Add(new EntityChange(GetTableName(entry), GetKey(entry, original: false), 'I', added));
                }

                if (changes.Count > 0)
                {
                    settings.Sink(changes);
                }
            }
            catch (Exception)
            {
                // 稽核不得影響存檔
            }
        }

        private void Discard(DbContext? context)
        {
            if (context != null)
            {
                _pending.Remove(context);
            }
        }

        private static char ToOperation(EntityState state) => state switch
        {
            EntityState.Added => 'I',
            EntityState.Deleted => 'D',
            _ => 'U',
        };

        private static string GetTableName(EntityEntry entry)
        {
            var table = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name;
            var schema = entry.Metadata.GetSchema();
            return String.IsNullOrEmpty(schema) || schema == "dbo" ? table : $"{schema}.{table}";
        }

        private static string GetKey(EntityEntry entry, bool original)
        {
            var key = entry.Metadata.FindPrimaryKey();
            if (key == null)
            {
                return "(no key)";
            }

            var value = String.Join(",", key.Properties.Select(p =>
            {
                var property = entry.Property(p.Name);
                return $"{p.Name}={(original ? property.OriginalValue : property.CurrentValue)}";
            }));
            return value.Length <= 256 ? value : value[..253] + "...";
        }

        private static bool ValueEquals(object? a, object? b)
        {
            if (a is byte[] x && b is byte[] y)
            {
                return x.AsSpan().SequenceEqual(y);
            }
            return Equals(a, b);
        }
    }
}
