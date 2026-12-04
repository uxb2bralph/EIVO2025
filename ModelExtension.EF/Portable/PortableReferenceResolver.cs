using Microsoft.EntityFrameworkCore;
using ModelCore.DataEntity;
using ModelCore.DTOs.Portable;

namespace ModelCore.Portable
{
    /// <summary>
    /// 匯入時將業務識別值（統編、字軌、幣別代碼）解析為目的端主鍵；目的端缺少時自動建立。
    /// 參照資料在每批匯入前先行建立並獨立提交，不與文件寫入共用交易，
    /// 因此文件批次失敗回滾時不會使快取中的主鍵失效。
    /// </summary>
    internal sealed class PortableReferenceResolver(ApplicationDbContext db, PortableImportOptions options, PortableImportResult result)
    {
        private readonly Dictionary<string, int> _orgs = new(StringComparer.Ordinal);
        private readonly Dictionary<(string TrackCode, short Year, short PeriodNo), int> _tracks = [];
        private readonly Dictionary<string, int> _currencies = new(StringComparer.OrdinalIgnoreCase);

        public async Task PrepareAsync(
            IEnumerable<PortableOrganizationRef?> orgs,
            IEnumerable<PortableTrackRef?> tracks,
            IEnumerable<PortableCurrencyRef?> currencies,
            CancellationToken ct)
        {
            bool created = false;
            created |= await PrepareOrganizationsAsync(orgs, ct);
            created |= await PrepareTracksAsync(tracks, ct);
            created |= await PrepareCurrenciesAsync(currencies, ct);

            if (created)
            {
                await db.SaveChangesAsync(ct);
                // 新建實體在 SaveChanges 後已取得主鍵，回填快取
                foreach (var e in db.ChangeTracker.Entries<Organization>())
                    if (!string.IsNullOrEmpty(e.Entity.ReceiptNo)) _orgs[e.Entity.ReceiptNo] = e.Entity.CompanyID;
                foreach (var e in db.ChangeTracker.Entries<InvoiceTrackCode>())
                    _tracks[(e.Entity.TrackCode, e.Entity.Year, e.Entity.PeriodNo)] = e.Entity.TrackID;
                foreach (var e in db.ChangeTracker.Entries<CurrencyType>())
                    if (!string.IsNullOrEmpty(e.Entity.AbbrevName)) _currencies[e.Entity.AbbrevName] = e.Entity.CurrencyID;
            }
            db.ChangeTracker.Clear();
        }

        public int? Organization(string? receiptNo)
            => !string.IsNullOrWhiteSpace(receiptNo) && _orgs.TryGetValue(receiptNo.Trim(), out var id) ? id : null;

        public int? Organization(PortableOrganizationRef? org) => Organization(org?.ReceiptNo);

        public int? Track(PortableTrackRef? track)
            => track != null && _tracks.TryGetValue((track.TrackCode, track.Year, track.PeriodNo), out var id) ? id : null;

        public int? Currency(PortableCurrencyRef? currency)
            => !string.IsNullOrWhiteSpace(currency?.AbbrevName) && _currencies.TryGetValue(currency.AbbrevName.Trim(), out var id) ? id : null;

        private async Task<bool> PrepareOrganizationsAsync(IEnumerable<PortableOrganizationRef?> refs, CancellationToken ct)
        {
            // 同一統編可能出現多次，優先採用帶有名稱的參照作為建立資料
            var pending = refs
                .Where(r => r != null && !string.IsNullOrWhiteSpace(r.ReceiptNo))
                .Select(r => r!)
                .GroupBy(r => r.ReceiptNo.Trim(), StringComparer.Ordinal)
                .Where(g => !_orgs.ContainsKey(g.Key))
                .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CompanyName != null).First(), StringComparer.Ordinal);
            if (pending.Count == 0) return false;

            var keys = pending.Keys.ToList();
            var existing = await db.Organization.AsNoTracking()
                .Where(o => keys.Contains(o.ReceiptNo!))
                .Select(o => new { o.ReceiptNo, o.CompanyID })
                .ToListAsync(ct);
            // 同統編有多筆時取最小 CompanyID（最早建立者）
            foreach (var g in existing.GroupBy(o => o.ReceiptNo!))
                _orgs[g.Key] = g.Min(o => o.CompanyID);

            bool created = false;
            foreach (var (receiptNo, src) in pending)
            {
                if (_orgs.ContainsKey(receiptNo)) continue;
                db.Organization.Add(new Organization
                {
                    ReceiptNo = receiptNo,
                    CompanyName = src.CompanyName,
                    Addr = src.Addr,
                    Phone = src.Phone,
                    ContactEmail = src.ContactEmail,
                    OrganizationStatus = new OrganizationStatus
                    {
                        CurrentLevel = options.AutoCreatedOrganizationLevel,
                    },
                });
                result.CreatedOrganizations.Add(receiptNo);
                created = true;
            }
            return created;
        }

        private async Task<bool> PrepareTracksAsync(IEnumerable<PortableTrackRef?> refs, CancellationToken ct)
        {
            var pending = refs
                .Where(r => r != null && !string.IsNullOrWhiteSpace(r.TrackCode))
                .Select(r => r!)
                .GroupBy(r => (r.TrackCode, r.Year, r.PeriodNo))
                .Where(g => !_tracks.ContainsKey(g.Key))
                .ToDictionary(g => g.Key, g => g.First());
            if (pending.Count == 0) return false;

            var codes = pending.Keys.Select(k => k.TrackCode).Distinct().ToList();
            var existing = await db.InvoiceTrackCode.AsNoTracking()
                .Where(t => codes.Contains(t.TrackCode))
                .Select(t => new { t.TrackCode, t.Year, t.PeriodNo, t.TrackID })
                .ToListAsync(ct);
            foreach (var t in existing)
                _tracks[(t.TrackCode, t.Year, t.PeriodNo)] = t.TrackID;

            bool created = false;
            foreach (var (key, src) in pending)
            {
                if (_tracks.ContainsKey(key)) continue;
                db.InvoiceTrackCode.Add(new InvoiceTrackCode
                {
                    TrackCode = key.TrackCode,
                    Year = key.Year,
                    PeriodNo = key.PeriodNo,
                    InvoiceType = src.InvoiceType,
                });
                result.CreatedTrackCodes.Add($"{key.Year}-{key.PeriodNo}-{key.TrackCode}");
                created = true;
            }
            return created;
        }

        private async Task<bool> PrepareCurrenciesAsync(IEnumerable<PortableCurrencyRef?> refs, CancellationToken ct)
        {
            var pending = refs
                .Where(r => r != null && !string.IsNullOrWhiteSpace(r.AbbrevName))
                .Select(r => r!)
                .GroupBy(r => r.AbbrevName!.Trim(), StringComparer.OrdinalIgnoreCase)
                .Where(g => !_currencies.ContainsKey(g.Key))
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            if (pending.Count == 0) return false;

            var all = await db.CurrencyType.AsNoTracking()
                .Select(c => new { c.CurrencyID, c.AbbrevName })
                .ToListAsync(ct);
            foreach (var c in all.Where(c => !string.IsNullOrEmpty(c.AbbrevName)))
                _currencies.TryAdd(c.AbbrevName!.Trim(), c.CurrencyID);

            // CurrencyID 非自動編號：優先沿用來源 ID，已被占用時取目前最大值 + 1
            var usedIds = all.Select(c => c.CurrencyID).ToHashSet();
            bool created = false;
            foreach (var (abbrev, src) in pending)
            {
                if (_currencies.ContainsKey(abbrev)) continue;
                int id = usedIds.Contains(src.CurrencyID) ? (usedIds.Count == 0 ? 1 : usedIds.Max() + 1) : src.CurrencyID;
                usedIds.Add(id);
                db.CurrencyType.Add(new CurrencyType
                {
                    CurrencyID = id,
                    AbbrevName = abbrev,
                    CurrencyName = src.CurrencyName,
                    FormatPattern = src.FormatPattern,
                    Decimals = src.Decimals,
                });
                result.CreatedCurrencies.Add(abbrev);
                created = true;
            }
            return created;
        }
    }
}
