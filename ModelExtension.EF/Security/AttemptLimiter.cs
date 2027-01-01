using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace ModelCore.Security
{
    /// <summary>
    /// 固定時間窗的次數限制（單一行程內的記憶體計數，重啟後歸零）。
    /// </summary>
    public sealed class AttemptLimiter(TimeProvider timeProvider)
    {
        private sealed class Entry
        {
            public int Count;
            public DateTimeOffset ExpiresAt;
        }

        private readonly object _lock = new();
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _pending = new(StringComparer.Ordinal);
        private DateTimeOffset _nextPurge;

        /// <summary>
        /// 所有計數皆未達上限時各加一並回傳 true；任一已達上限則全部不計並回傳 false。
        /// 上限小於等於 0 表示不限制。
        /// </summary>
        public bool TryAcquire(TimeSpan window, params (string Key, int Limit)[] rules)
        {
            lock (_lock)
            {
                var now = timeProvider.GetUtcNow();
                Purge(now);

                var active = rules.Where(r => r.Limit > 0).ToList();
                if (active.Any(r => Find(r.Key, now) is { } entry && entry.Count >= r.Limit))
                {
                    return false;
                }

                foreach (var (key, _) in active)
                {
                    var entry = Find(key, now);
                    if (entry == null)
                    {
                        _entries[key] = entry = new Entry { ExpiresAt = now + window };
                    }
                    entry.Count++;
                }
                return true;
            }
        }

        /// <summary>
        /// 開始一次結果未定的嘗試，須以 <see cref="Complete"/> 結束。已失敗次數達上限時回傳 false；
        /// 「已失敗＋進行中」達上限時等候進行中的結果，逾時才回傳 false，故同時進行也不會超過上限。
        /// </summary>
        public bool TryBegin(TimeSpan timeout, params (string Key, int Limit)[] rules)
        {
            var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
            lock (_lock)
            {
                while (true)
                {
                    var now = timeProvider.GetUtcNow();
                    Purge(now);

                    var active = rules.Where(r => r.Limit > 0)
                        .Select(r => (r.Key, r.Limit, Failed: Find(r.Key, now)?.Count ?? 0, Pending: _pending.GetValueOrDefault(r.Key)))
                        .ToList();
                    if (active.Any(r => r.Failed >= r.Limit))
                    {
                        return false;
                    }

                    if (active.All(r => r.Failed + r.Pending < r.Limit))
                    {
                        foreach (var (key, _) in rules)
                        {
                            _pending[key] = _pending.GetValueOrDefault(key) + 1;
                        }
                        return true;
                    }

                    var remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0)
                    {
                        return false;
                    }
                    Monitor.Wait(_lock, (int)remaining);
                }
            }
        }

        /// <summary>結束 <see cref="TryBegin"/> 開始的嘗試。</summary>
        /// <param name="failed">是否計為失敗。</param>
        /// <param name="resetKey">驗證成功時要清除失敗次數的鍵值。</param>
        public void Complete(TimeSpan window, bool failed, string? resetKey, params (string Key, int Limit)[] rules)
        {
            lock (_lock)
            {
                var now = timeProvider.GetUtcNow();
                foreach (var (key, limit) in rules)
                {
                    if (_pending.TryGetValue(key, out var pending) && pending > 1)
                    {
                        _pending[key] = pending - 1;
                    }
                    else
                    {
                        _pending.Remove(key);
                    }

                    if (failed && limit > 0)
                    {
                        var entry = Find(key, now);
                        if (entry == null)
                        {
                            _entries[key] = entry = new Entry { ExpiresAt = now + window };
                        }
                        entry.Count++;
                    }
                }

                if (resetKey != null)
                {
                    _entries.Remove(resetKey);
                }
                Monitor.PulseAll(_lock);
            }
        }

        private Entry? Find(string key, DateTimeOffset now)
            => _entries.TryGetValue(key, out var entry) && entry.ExpiresAt > now ? entry : null;

        private void Purge(DateTimeOffset now)
        {
            if (now < _nextPurge)
            {
                return;
            }

            _nextPurge = now + TimeSpan.FromMinutes(1);
            foreach (var key in _entries.Where(e => e.Value.ExpiresAt <= now).Select(e => e.Key).ToList())
            {
                _entries.Remove(key);
            }
        }
    }
}
