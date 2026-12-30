using System;
using System.Collections.Generic;
using System.Linq;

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

        /// <summary>退回一次計數。</summary>
        public void Release(string key)
        {
            lock (_lock)
            {
                if (_entries.TryGetValue(key, out var entry) && --entry.Count <= 0)
                {
                    _entries.Remove(key);
                }
            }
        }

        public void Reset(string key)
        {
            lock (_lock)
            {
                _entries.Remove(key);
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
