using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommonLib.Core.DataWork;
using Microsoft.EntityFrameworkCore;
using ModelCore.DataEntity;
using ModelCore.DTOs.Portable;
using ModelCore.Locale;

namespace ModelCore.Portable
{
    public interface IPortableDataService
    {
        Task<List<InvoicePortableDto>> ExportInvoicesAsync(IQueryable<InvoiceItem> query, PortableExportOptions? options = null, CancellationToken ct = default);
        IAsyncEnumerable<InvoicePortableDto> ExportInvoicesStreamAsync(IQueryable<InvoiceItem> query, PortableExportOptions? options = null, CancellationToken ct = default);
        Task<List<AllowancePortableDto>> ExportAllowancesAsync(IQueryable<InvoiceAllowance> query, PortableExportOptions? options = null, CancellationToken ct = default);
        IAsyncEnumerable<AllowancePortableDto> ExportAllowancesStreamAsync(IQueryable<InvoiceAllowance> query, PortableExportOptions? options = null, CancellationToken ct = default);

        Task<PortableImportResult> ImportInvoicesAsync(IAsyncEnumerable<InvoicePortableDto> items, PortableImportOptions? options = null, CancellationToken ct = default);
        Task<PortableImportResult> ImportAllowancesAsync(IAsyncEnumerable<AllowancePortableDto> items, PortableImportOptions? options = null, CancellationToken ct = default);
        Task<PortableImportResult> ImportInvoicesAsync(Stream input, PortableImportOptions? options = null, CancellationToken ct = default);
        Task<PortableImportResult> ImportAllowancesAsync(Stream input, PortableImportOptions? options = null, CancellationToken ct = default);
    }

    /// <summary>
    /// 發票 / 折讓的跨實例匯出、匯入服務。
    /// <para>匯出：<see cref="IQueryable{T}"/> 依主鍵 keyset 分批，直接投影成 DTO。
    /// 傳入的 query 只應包含篩選條件（Where），不要帶 Skip/Take。</para>
    /// <para>匯入：解析參照（缺少時自動建立）→ 重複偵測 → 每批一個交易寫入；
    /// 文件一律標為已完成、不寫入 DataProcessQueue（不會上傳財政部）。
    /// 匯入期間會清空此 DbContext 的 ChangeTracker，請勿與其他未提交的異動共用同一個 context。</para>
    /// </summary>
    public class PortableDataService(ApplicationDbContext db) : IPortableDataService
    {
        public PortableDataService(GenericDbContext<ApplicationDbContext> models) : this(models.DataContext) { }

        #region 匯出

        public async Task<List<InvoicePortableDto>> ExportInvoicesAsync(IQueryable<InvoiceItem> query, PortableExportOptions? options = null, CancellationToken ct = default)
        {
            var list = new List<InvoicePortableDto>();
            await foreach (var item in ExportInvoicesStreamAsync(query, options, ct))
                list.Add(item);
            return list;
        }

        public async IAsyncEnumerable<InvoicePortableDto> ExportInvoicesStreamAsync(IQueryable<InvoiceItem> query, PortableExportOptions? options = null,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            int size = Math.Max(1, (options ?? new()).BatchSize);
            int lastId = int.MinValue;
            while (true)
            {
                var batch = await query.AsNoTracking()
                    .Where(i => i.InvoiceID > lastId)
                    .OrderBy(i => i.InvoiceID)
                    .Take(size)
                    .Select(PortableProjections.Invoice)
                    .AsSplitQuery()
                    .ToListAsync(ct);

                foreach (var item in batch)
                    yield return item;

                if (batch.Count < size) yield break;
                lastId = batch[^1].SourceInvoiceID;
            }
        }

        public async Task<List<AllowancePortableDto>> ExportAllowancesAsync(IQueryable<InvoiceAllowance> query, PortableExportOptions? options = null, CancellationToken ct = default)
        {
            var list = new List<AllowancePortableDto>();
            await foreach (var item in ExportAllowancesStreamAsync(query, options, ct))
                list.Add(item);
            return list;
        }

        public async IAsyncEnumerable<AllowancePortableDto> ExportAllowancesStreamAsync(IQueryable<InvoiceAllowance> query, PortableExportOptions? options = null,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            int size = Math.Max(1, (options ?? new()).BatchSize);
            int lastId = int.MinValue;
            while (true)
            {
                var batch = await query.AsNoTracking()
                    .Where(a => a.AllowanceID > lastId)
                    .OrderBy(a => a.AllowanceID)
                    .Take(size)
                    .Select(PortableProjections.Allowance)
                    .AsSplitQuery()
                    .ToListAsync(ct);

                foreach (var item in batch)
                    yield return item;

                if (batch.Count < size) yield break;
                lastId = batch[^1].SourceAllowanceID;
            }
        }

        #endregion

        #region 檔案格式（NDJSON：表頭 / 資料列 / 表尾）

        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // 中文保持可讀；輸出為檔案，不嵌入 HTML
            WriteIndented = false,
        };

        private static readonly UTF8Encoding Utf8NoBom = new(false);

        /// <summary>
        /// 將資料寫成 NDJSON。需要壓縮時由呼叫端傳入 GZipStream；需要加密時由呼叫端包裝串流。
        /// </summary>
        public static async Task<PortableFooter> WriteAsync<T>(Stream output, string kind, IAsyncEnumerable<T> items, string? source = null, CancellationToken ct = default)
        {
            using var writer = new StreamWriter(output, Utf8NoBom, bufferSize: 65536, leaveOpen: true) { NewLine = "\n" };
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            await writer.WriteLineAsync(JsonSerializer.Serialize(new PortableHeader { Kind = kind, Source = source }, JsonOptions));

            int count = 0;
            await foreach (var item in items.WithCancellation(ct))
            {
                var line = JsonSerializer.Serialize(item, JsonOptions);
                hash.AppendData(Encoding.UTF8.GetBytes(line));
                await writer.WriteLineAsync(line);
                count++;
            }

            var footer = new PortableFooter { Count = count, Sha256 = Convert.ToHexStringLower(hash.GetHashAndReset()) };
            await writer.WriteLineAsync(JsonSerializer.Serialize(footer, JsonOptions));
            await writer.FlushAsync(ct);
            return footer;
        }

        /// <summary>
        /// 讀取 NDJSON 資料列。表尾的筆數 / 雜湊在全部讀完後才驗證；
        /// 匯入前應先以 <see cref="VerifyAsync"/> 檢查整個檔案，避免匯入到一半才發現檔案損毀。
        /// </summary>
        public static async IAsyncEnumerable<T> ReadAsync<T>(Stream input, string expectedKind, [EnumeratorCancellation] CancellationToken ct = default)
        {
            using var reader = new StreamReader(input, Utf8NoBom, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var header = ParseHeader(await reader.ReadLineAsync(ct), expectedKind);
            PortableFooter? footer = null;
            int count = 0;

            string? line;
            while ((line = await reader.ReadLineAsync(ct)) != null)
            {
                if (line.Length == 0) continue;
                if (footer != null)
                    throw new PortableFormatException("表尾之後仍有資料。");
                if (IsFooter(line))
                {
                    footer = JsonSerializer.Deserialize<PortableFooter>(line, JsonOptions);
                    continue;
                }
                hash.AppendData(Encoding.UTF8.GetBytes(line));
                count++;
                yield return JsonSerializer.Deserialize<T>(line, JsonOptions)
                    ?? throw new PortableFormatException($"第 {count} 筆資料為空。");
            }

            VerifyFooter(footer, count, hash.GetHashAndReset());
        }

        /// <summary>完整掃描檔案，驗證表頭、筆數與雜湊；不反序列化資料內容。</summary>
        public static async Task<PortableHeader> VerifyAsync(Stream input, string expectedKind, CancellationToken ct = default)
        {
            using var reader = new StreamReader(input, Utf8NoBom, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var header = ParseHeader(await reader.ReadLineAsync(ct), expectedKind);
            PortableFooter? footer = null;
            int count = 0;
            string? line;
            while ((line = await reader.ReadLineAsync(ct)) != null)
            {
                if (line.Length == 0) continue;
                if (footer != null) throw new PortableFormatException("表尾之後仍有資料。");
                if (IsFooter(line))
                {
                    footer = JsonSerializer.Deserialize<PortableFooter>(line, JsonOptions);
                    continue;
                }
                hash.AppendData(Encoding.UTF8.GetBytes(line));
                count++;
            }
            VerifyFooter(footer, count, hash.GetHashAndReset());
            return header;
        }

        private static PortableHeader ParseHeader(string? line, string expectedKind)
        {
            PortableHeader? header = null;
            try { header = string.IsNullOrEmpty(line) ? null : JsonSerializer.Deserialize<PortableHeader>(line, JsonOptions); }
            catch (JsonException) { }
            if (header == null || header.Type != "header" || header.Format != PortableHeader.FormatName)
                throw new PortableFormatException("不是有效的可攜式資料檔（缺少表頭）。");
            if (header.SchemaVersion > PortableHeader.CurrentSchemaVersion)
                throw new PortableFormatException($"檔案結構版本 {header.SchemaVersion} 高於程式支援的版本 {PortableHeader.CurrentSchemaVersion}。");
            if (!string.Equals(header.Kind, expectedKind, StringComparison.OrdinalIgnoreCase))
                throw new PortableFormatException($"檔案資料種類為 {header.Kind}，預期為 {expectedKind}。");
            return header;
        }

        private static bool IsFooter(string line) => line.StartsWith("{\"type\":\"footer\"", StringComparison.Ordinal);

        private static void VerifyFooter(PortableFooter? footer, int count, byte[] sha)
        {
            if (footer == null)
                throw new PortableFormatException("檔案不完整（缺少表尾）。");
            if (footer.Count != count)
                throw new PortableFormatException($"筆數不符：表尾 {footer.Count}，實際 {count}。");
            if (!string.Equals(footer.Sha256, Convert.ToHexStringLower(sha), StringComparison.OrdinalIgnoreCase))
                throw new PortableFormatException("檔案雜湊不符，內容可能遭修改或損毀。");
        }

        #endregion

        #region 匯入

        /// <summary>先驗證檔案完整性再匯入；串流必須可 Seek。</summary>
        public async Task<PortableImportResult> ImportInvoicesAsync(Stream input, PortableImportOptions? options = null, CancellationToken ct = default)
        {
            await VerifySeekableAsync(input, PortableKind.Invoice, ct);
            return await ImportInvoicesAsync(ReadAsync<InvoicePortableDto>(input, PortableKind.Invoice, ct), options, ct);
        }

        /// <summary>先驗證檔案完整性再匯入；串流必須可 Seek。</summary>
        public async Task<PortableImportResult> ImportAllowancesAsync(Stream input, PortableImportOptions? options = null, CancellationToken ct = default)
        {
            await VerifySeekableAsync(input, PortableKind.Allowance, ct);
            return await ImportAllowancesAsync(ReadAsync<AllowancePortableDto>(input, PortableKind.Allowance, ct), options, ct);
        }

        private static async Task VerifySeekableAsync(Stream input, string kind, CancellationToken ct)
        {
            if (!input.CanSeek)
                throw new ArgumentException("匯入串流必須可 Seek，以便先驗證檔案完整性。", nameof(input));
            long start = input.Position;
            await VerifyAsync(input, kind, ct);
            input.Position = start;
        }

        public async Task<PortableImportResult> ImportInvoicesAsync(IAsyncEnumerable<InvoicePortableDto> items, PortableImportOptions? options = null, CancellationToken ct = default)
        {
            options ??= new();
            var result = new PortableImportResult();
            var resolver = new PortableReferenceResolver(db, options, result);
            var seen = new HashSet<(string, string, int)>();

            await foreach (var batch in Chunk(items, Math.Max(1, options.BatchSize), ct))
            {
                await resolver.PrepareAsync(
                    batch.SelectMany(InvoiceOrganizations),
                    batch.Select(d => d.Track),
                    batch.Select(d => d.Amount?.Currency),
                    ct);

                var existing = await LoadInvoiceKeysAsync(batch.Select(d => d.No), ct);

                var candidates = new List<(InvoicePortableDto Dto, PortableImportEntry Entry)>();
                foreach (var d in batch)
                {
                    var entry = new PortableImportEntry { SourceID = d.SourceInvoiceID, Key = $"{d.TrackCode}{d.No}" };
                    result.Entries.Add(entry);

                    if (string.IsNullOrWhiteSpace(d.TrackCode) || string.IsNullOrWhiteSpace(d.No))
                    {
                        Fail(entry, "缺少字軌或發票號碼。");
                        continue;
                    }
                    var key = (d.TrackCode!, d.No!, PeriodKey(d.InvoiceDate));
                    if (existing.Contains(key) || !seen.Add(key))
                    {
                        Conflict(entry, options, "目的端已有相同字軌、號碼及期別的發票。");
                        continue;
                    }
                    candidates.Add((d, entry));
                }

                await SaveCandidatesAsync(candidates,
                    d => { var item = BuildInvoice(d, resolver, options); return (item, () => item.InvoiceID); },
                    ct);
            }
            return result;
        }

        public async Task<PortableImportResult> ImportAllowancesAsync(IAsyncEnumerable<AllowancePortableDto> items, PortableImportOptions? options = null, CancellationToken ct = default)
        {
            options ??= new();
            var result = new PortableImportResult();
            var resolver = new PortableReferenceResolver(db, options, result);
            var seen = new HashSet<(string, string)>();

            await foreach (var batch in Chunk(items, Math.Max(1, options.BatchSize), ct))
            {
                await resolver.PrepareAsync(
                    batch.SelectMany(AllowanceOrganizations),
                    [],
                    batch.Select(d => d.Currency),
                    ct);

                var invoiceRefs = batch.Select(d => d.Invoice)
                    .Concat(batch.SelectMany(d => d.Items.Select(t => t.ProductItemInvoice)))
                    .Where(r => r != null).Select(r => r!).ToList();
                var invoiceLookup = await LoadInvoiceLookupAsync(invoiceRefs, ct);
                var productItemLookup = await LoadProductItemLookupAsync(invoiceLookup.Values.SelectMany(v => v.Select(x => x.InvoiceID)), ct);

                var numbers = batch.Where(d => !string.IsNullOrWhiteSpace(d.AllowanceNumber)).Select(d => d.AllowanceNumber!).Distinct().ToList();
                var existing = (await db.InvoiceAllowance.AsNoTracking()
                        .Where(a => numbers.Contains(a.AllowanceNumber!))
                        .Select(a => new { a.AllowanceNumber, a.SellerId })
                        .ToListAsync(ct))
                    .Select(a => (a.AllowanceNumber!, a.SellerId ?? ""))
                    .ToHashSet();

                var candidates = new List<(AllowancePortableDto Dto, PortableImportEntry Entry)>();
                foreach (var d in batch)
                {
                    var entry = new PortableImportEntry { SourceID = d.SourceAllowanceID, Key = d.AllowanceNumber };
                    result.Entries.Add(entry);

                    if (string.IsNullOrWhiteSpace(d.AllowanceNumber))
                    {
                        Fail(entry, "缺少折讓單號。");
                        continue;
                    }
                    var key = (d.AllowanceNumber!, d.SellerId ?? "");
                    if (existing.Contains(key) || !seen.Add(key))
                    {
                        Conflict(entry, options, "目的端已有相同賣方統編及折讓單號的折讓證明。");
                        continue;
                    }
                    candidates.Add((d, entry));
                }

                await SaveCandidatesAsync(candidates,
                    d =>
                    {
                        var item = BuildAllowance(d, resolver, options, invoiceLookup, productItemLookup, out var warning);
                        return (item, () => item.AllowanceID, warning);
                    },
                    ct);
            }
            return result;
        }

        /// <summary>
        /// 整批一個交易寫入；失敗時回滾並改逐筆寫入，以找出問題資料，其餘照常匯入。
        /// </summary>
        private async Task SaveCandidatesAsync<TDto>(
            List<(TDto Dto, PortableImportEntry Entry)> candidates,
            Func<TDto, (object Root, Func<int> TargetId, string? Warning)> build,
            CancellationToken ct)
        {
            if (candidates.Count == 0) return;

            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var built = candidates.Select(c => (c.Entry, Built: build(c.Dto))).ToList();
                foreach (var b in built) db.Add(b.Built.Root);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                foreach (var (entry, b) in built)
                    Imported(entry, b.TargetId(), b.Warning);
                db.ChangeTracker.Clear();
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // 交易已隨 using 回滾；清除已追蹤的實體後改逐筆寫入（單筆時等同重試一次以取得錯誤訊息）
                db.ChangeTracker.Clear();
            }

            foreach (var (dto, entry) in candidates)
            {
                try
                {
                    await using var tx = await db.Database.BeginTransactionAsync(ct);
                    var b = build(dto);
                    db.Add(b.Root);
                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                    Imported(entry, b.TargetId(), b.Warning);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Fail(entry, (ex.InnerException ?? ex).Message);
                }
                finally
                {
                    db.ChangeTracker.Clear();
                }
            }
        }

        private Task SaveCandidatesAsync<TDto>(
            List<(TDto Dto, PortableImportEntry Entry)> candidates,
            Func<TDto, (object Root, Func<int> TargetId)> build,
            CancellationToken ct)
            => SaveCandidatesAsync(candidates, d => { var (root, id) = build(d); return (root, id, (string?)null); }, ct);

        private static void Imported(PortableImportEntry entry, int targetId, string? warning)
        {
            entry.Status = PortableImportStatus.Imported;
            entry.TargetID = targetId;
            entry.Message = warning;
        }

        private static void Fail(PortableImportEntry entry, string message)
        {
            entry.Status = PortableImportStatus.Failed;
            entry.Message = message;
        }

        private static void Conflict(PortableImportEntry entry, PortableImportOptions options, string message)
        {
            entry.Status = options.ConflictPolicy == PortableConflictPolicy.Skip ? PortableImportStatus.Skipped : PortableImportStatus.Failed;
            entry.Message = message;
        }

        #endregion

        #region 實體建立

        private CDS_Document BuildDocument(PortableDocumentDto? src, Naming.DocumentTypeDefinition defaultType, DateTime? defaultDate,
            string? ownerReceiptNo, PortableReferenceResolver resolver, PortableImportOptions options)
        {
            // 有來源文件資料時忠實沿用其擁有者（來源未設定就不補）；
            // 衍生文件（作廢等）不在檔案中，才以原單擁有者 / 賣方統編作為擁有者（與線上作廢一致）
            var ownerId = resolver.Organization(src != null ? src.OwnerReceiptNo : ownerReceiptNo);
            return new CDS_Document
            {
                DocType = src?.DocType ?? (int)defaultType,
                DocDate = src?.DocDate ?? defaultDate ?? DateTime.Now,
                ProcessType = src?.ProcessType,
                CurrentStep = options.CompletedStep,
                DocumentOwner = ownerId.HasValue
                    ? new DocumentOwner { OwnerID = ownerId.Value, ClientID = src?.OwnerClientID }
                    : null,
            };
        }

        /// <summary>作廢等衍生文件：獨立 CDS_Document，經 DerivedDocument 掛在原單之下（與線上作廢一致）。</summary>
        private DerivedDocument BuildDerivedDocument(CDS_Document parent, Naming.DocumentTypeDefinition type, DateTime? date,
            string? ownerReceiptNo, PortableReferenceResolver resolver, PortableImportOptions options)
            => new()
            {
                CDS_Document = BuildDocument(null, type, date, ownerReceiptNo, resolver, options),
                ParentDocument = parent,
            };

        private static IEnumerable<PortableOrganizationRef?> InvoiceOrganizations(InvoicePortableDto d)
        {
            yield return d.Seller;
            yield return d.Donation;
            yield return d.InvoiceSeller?.Organization;
            yield return d.InvoiceBuyer?.Organization;
            yield return d.PurchaseOrder?.Seller;
            if (!string.IsNullOrWhiteSpace(d.Document?.OwnerReceiptNo))
                yield return new PortableOrganizationRef { ReceiptNo = d.Document.OwnerReceiptNo };
        }

        private static IEnumerable<PortableOrganizationRef?> AllowanceOrganizations(AllowancePortableDto d)
        {
            yield return d.AllowanceSeller?.Organization;
            yield return d.AllowanceBuyer?.Organization;
            if (!string.IsNullOrWhiteSpace(d.Document?.OwnerReceiptNo))
                yield return new PortableOrganizationRef { ReceiptNo = d.Document.OwnerReceiptNo };
        }

        private InvoiceItem BuildInvoice(InvoicePortableDto d, PortableReferenceResolver r, PortableImportOptions options)
        {
            var doc = BuildDocument(d.Document, Naming.DocumentTypeDefinition.E_Invoice, d.InvoiceDate, d.Seller?.ReceiptNo, r, options);
            var item = new InvoiceItem
            {
                CDS_Document = doc,
                TrackCode = d.TrackCode,
                No = d.No,
                InvoiceDate = d.InvoiceDate,
                CheckNo = d.CheckNo,
                Remark = d.Remark,
                BuyerRemark = d.BuyerRemark,
                CustomsClearanceMark = d.CustomsClearanceMark,
                TaxCenter = d.TaxCenter,
                PermitDate = d.PermitDate,
                PermitWord = d.PermitWord,
                PermitNumber = d.PermitNumber,
                Category = d.Category,
                RelateNumber = d.RelateNumber,
                InvoiceType = d.InvoiceType,
                GroupMark = d.GroupMark,
                DonateMark = d.DonateMark,
                RandomNo = d.RandomNo,
                BondedAreaConfirm = d.BondedAreaConfirm,
                PrintMark = d.PrintMark,
                ProcessType = d.ProcessType,
                SellerID = r.Organization(d.Seller),
                DonationID = r.Organization(d.Donation),
                TrackID = r.Track(d.Track),
            };

            if (d.InvoiceSeller is { } s)
                item.InvoiceSeller = new InvoiceSeller
                {
                    ReceiptNo = s.ReceiptNo, Name = s.Name, CustomerName = s.CustomerName, PostCode = s.PostCode,
                    Address = s.Address, CustomerID = s.CustomerID, ContactName = s.ContactName, Phone = s.Phone,
                    EMail = s.EMail, Fax = s.Fax, PersonInCharge = s.PersonInCharge, RoleRemark = s.RoleRemark,
                    SellerID = r.Organization(s.Organization),
                };
            if (d.InvoiceBuyer is { } b)
                item.InvoiceBuyer = new InvoiceBuyer
                {
                    ReceiptNo = b.ReceiptNo, Name = b.Name, CustomerName = b.CustomerName, PostCode = b.PostCode,
                    Address = b.Address, CustomerID = b.CustomerID, ContactName = b.ContactName, Phone = b.Phone,
                    EMail = b.EMail, Fax = b.Fax, PersonInCharge = b.PersonInCharge, RoleRemark = b.RoleRemark,
                    CustomerNumber = b.CustomerNumber, BuyerMark = b.BuyerMark,
                    BuyerID = r.Organization(b.Organization),
                };
            if (d.Amount is { } a)
                item.InvoiceAmountType = new InvoiceAmountType
                {
                    TaxType = a.TaxType, SalesAmount = a.SalesAmount, TaxAmount = a.TaxAmount, TaxRate = a.TaxRate,
                    TotalAmount = a.TotalAmount, TotalAmountInChinese = a.TotalAmountInChinese, DiscountAmount = a.DiscountAmount,
                    Adjustment = a.Adjustment, OriginalCurrencyAmount = a.OriginalCurrencyAmount, ExchangeRate = a.ExchangeRate,
                    FreeTaxSalesAmount = a.FreeTaxSalesAmount, ZeroTaxSalesAmount = a.ZeroTaxSalesAmount,
                    BondedAreaConfirm = a.BondedAreaConfirm, ZeroTaxRateReason = a.ZeroTaxRateReason,
                    CurrencyID = r.Currency(a.Currency),
                };
            if (d.Carrier is { } c)
                item.InvoiceCarrier = new InvoiceCarrier { CarrierType = c.CarrierType, CarrierNo = c.CarrierNo, CarrierNo2 = c.CarrierNo2 };
            if (d.InvoiceDonation is { } dn)
                item.InvoiceDonation = new InvoiceDonation { AgencyCode = dn.AgencyCode };
            if (d.Extension is { } e)
                item.InvoiceItemExtension = new InvoiceItemExtension
                {
                    ExtraRemark = e.ExtraRemark, ProjectNo = e.ProjectNo, PurchaseNo = e.PurchaseNo, StampDutyFlag = e.StampDutyFlag,
                };
            if (d.PurchaseOrder is { } po)
                item.InvoicePurchaseOrder = new InvoicePurchaseOrder
                {
                    OrderNo = po.OrderNo, PurchaseDate = po.PurchaseDate, SellerID = r.Organization(po.Seller),
                };

            foreach (var p in d.Products)
            {
                var product = new InvoiceProduct { Brief = p.Brief };
                foreach (var t in p.Items)
                    product.InvoiceProductItem.Add(new InvoiceProductItem
                    {
                        No = t.No, Spec = t.Spec, Piece = t.Piece, Piece2 = t.Piece2, PieceUnit = t.PieceUnit, PieceUnit2 = t.PieceUnit2,
                        Weight = t.Weight, WeightUnit = t.WeightUnit, UnitFreight = t.UnitFreight, UnitCost = t.UnitCost,
                        UnitCost2 = t.UnitCost2, FreightAmount = t.FreightAmount, CostAmount = t.CostAmount, CostAmount2 = t.CostAmount2,
                        OriginalPrice = t.OriginalPrice, Remark = t.Remark, RelateNumber = t.RelateNumber, TaxType = t.TaxType, ItemNo = t.ItemNo,
                    });
                item.Product.Add(product);
            }

            if (d.Cancellation is { } x)
            {
                item.InvoiceCancellation = new InvoiceCancellation
                {
                    CancellationNo = x.CancellationNo, CancelDate = x.CancelDate, CancelReason = x.CancelReason,
                    ReturnTaxDocumentNo = x.ReturnTaxDocumentNo, Remark = x.Remark,
                };
                doc.ChildDocument.Add(BuildDerivedDocument(doc, Naming.DocumentTypeDefinition.E_InvoiceCancellation,
                    x.CancelDate, d.Document?.OwnerReceiptNo ?? d.Seller?.ReceiptNo, r, options));
            }
            return item;
        }

        private InvoiceAllowance BuildAllowance(AllowancePortableDto d, PortableReferenceResolver r, PortableImportOptions options,
            Dictionary<(string, string), List<InvoiceKey>> invoiceLookup,
            Dictionary<(int, short), int> productItemLookup,
            out string? warning)
        {
            var warnings = new List<string>();
            var ownerReceiptNo = d.AllowanceSeller?.ReceiptNo ?? d.SellerId;
            var doc = BuildDocument(d.Document, Naming.DocumentTypeDefinition.E_Allowance, d.AllowanceDate, ownerReceiptNo, r, options);

            int? invoiceId = null;
            if (d.Invoice != null)
            {
                invoiceId = MatchInvoice(invoiceLookup, d.Invoice);
                if (invoiceId == null)
                    warnings.Add($"找不到原發票 {d.Invoice.TrackCode}{d.Invoice.No}，InvoiceID 保留空值。");
            }

            var item = new InvoiceAllowance
            {
                CDS_Document = doc,
                AllowanceNumber = d.AllowanceNumber,
                AllowanceType = d.AllowanceType,
                AllowanceDate = d.AllowanceDate,
                TotalAmount = d.TotalAmount,
                TaxAmount = d.TaxAmount,
                SellerId = d.SellerId,
                BuyerId = d.BuyerId,
                IssueDate = d.IssueDate,
                InvoiceID = invoiceId,
                CurrencyID = r.Currency(d.Currency),
            };

            if (d.AllowanceSeller is { } s)
                item.InvoiceAllowanceSeller = new InvoiceAllowanceSeller
                {
                    ReceiptNo = s.ReceiptNo, Name = s.Name, CustomerName = s.CustomerName, PostCode = s.PostCode,
                    Address = s.Address, CustomerID = s.CustomerID, ContactName = s.ContactName, Phone = s.Phone,
                    EMail = s.EMail, Fax = s.Fax, PersonInCharge = s.PersonInCharge, RoleRemark = s.RoleRemark,
                    SellerID = r.Organization(s.Organization),
                };
            if (d.AllowanceBuyer is { } b)
                item.InvoiceAllowanceBuyer = new InvoiceAllowanceBuyer
                {
                    ReceiptNo = b.ReceiptNo, Name = b.Name, CustomerName = b.CustomerName, PostCode = b.PostCode,
                    Address = b.Address, CustomerID = b.CustomerID, ContactName = b.ContactName, Phone = b.Phone,
                    EMail = b.EMail, Fax = b.Fax, PersonInCharge = b.PersonInCharge, RoleRemark = b.RoleRemark,
                    BuyerID = r.Organization(b.Organization),
                };
            if (d.ExtraRemark != null)
                item.InvoiceAllowanceItemExtension = new InvoiceAllowanceItemExtension { ExtraRemark = d.ExtraRemark };

            int unresolvedItems = 0;
            foreach (var t in d.Items)
            {
                int? productItemId = null;
                int? itemInvoiceId = null;
                if (t.ProductItemInvoice != null && t.ProductItemNo.HasValue)
                {
                    var inv = MatchInvoice(invoiceLookup, t.ProductItemInvoice);
                    itemInvoiceId = inv;
                    if (inv.HasValue && productItemLookup.TryGetValue((inv.Value, t.ProductItemNo.Value), out var pid))
                        productItemId = pid;
                    else
                        unresolvedItems++;
                }
                var allowanceItem = new InvoiceAllowanceItem
                {
                    No = t.No, InvoiceNo = t.InvoiceNo, InvoiceDate = t.InvoiceDate, Piece = t.Piece, Piece2 = t.Piece2,
                    PieceUnit = t.PieceUnit, PieceUnit2 = t.PieceUnit2, Amount = t.Amount, Amount2 = t.Amount2, Tax = t.Tax,
                    UnitCost = t.UnitCost, UnitCost2 = t.UnitCost2, ItemNo = t.ItemNo, OriginalSequenceNo = t.OriginalSequenceNo,
                    OriginalDescription = t.OriginalDescription, TaxType = t.TaxType, Remark = t.Remark,
                    ProductItemID = productItemId,
                };

                //折讓品項對應原發票的沖帳紀錄(Status = 1 有效)：原發票優先取品項所屬發票，
                //否則品項發票號碼與折讓主檔原發票相同時沿用主檔 InvoiceID；皆無法對應則不建立
                itemInvoiceId ??= invoiceId.HasValue && d.Invoice != null && t.InvoiceNo == $"{d.Invoice.TrackCode}{d.Invoice.No}"
                    ? invoiceId
                    : null;
                if (itemInvoiceId.HasValue)
                {
                    allowanceItem.InvoiceAllowanceAccounting.Add(new InvoiceAllowanceAccounting
                    {
                        InvoiceID = itemInvoiceId.Value,
                        Status = 1,
                    });
                }

                item.InvoiceAllowanceDetails.Add(allowanceItem);
            }
            if (unresolvedItems > 0)
                warnings.Add($"{unresolvedItems} 筆折讓品項找不到原發票品項，ProductItemID 保留空值。");

            if (d.Cancellation is { } x)
            {
                item.InvoiceAllowanceCancellation = new InvoiceAllowanceCancellation
                {
                    CancelDate = x.CancelDate, CancelReason = x.CancelReason, Remark = x.Remark,
                };
                doc.ChildDocument.Add(BuildDerivedDocument(doc, Naming.DocumentTypeDefinition.E_AllowanceCancellation,
                    x.CancelDate, d.Document?.OwnerReceiptNo ?? ownerReceiptNo, r, options));
            }

            warning = warnings.Count > 0 ? string.Join(" ", warnings) : null;
            return item;
        }

        #endregion

        #region 重複偵測與發票參照

        /// <summary>
        /// 發票期別鍵：年 * 10 + 期別（1~6，每兩個月一期）。同字軌號碼會隔期重複使用，需以期別區分。
        /// </summary>
        private static int PeriodKey(DateTime? date) => date.HasValue ? date.Value.Year * 10 + (date.Value.Month + 1) / 2 : 0;

        private async Task<HashSet<(string, string, int)>> LoadInvoiceKeysAsync(IEnumerable<string?> nos, CancellationToken ct)
        {
            var list = nos.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().ToList();
            if (list.Count == 0) return [];
            var rows = await db.InvoiceItem.AsNoTracking()
                .Where(i => list.Contains(i.No!))
                .Select(i => new { i.TrackCode, i.No, i.InvoiceDate })
                .ToListAsync(ct);
            return rows.Select(i => (i.TrackCode ?? "", i.No!, PeriodKey(i.InvoiceDate))).ToHashSet();
        }

        private record InvoiceKey(int InvoiceID, DateTime? InvoiceDate, string? SellerReceiptNo);

        private async Task<Dictionary<(string, string), List<InvoiceKey>>> LoadInvoiceLookupAsync(List<PortableInvoiceRef> refs, CancellationToken ct)
        {
            var nos = refs.Where(r => !string.IsNullOrWhiteSpace(r.No)).Select(r => r.No!).Distinct().ToList();
            if (nos.Count == 0) return [];
            var rows = await db.InvoiceItem.AsNoTracking()
                .Where(i => nos.Contains(i.No!))
                .Select(i => new { i.InvoiceID, i.TrackCode, i.No, i.InvoiceDate, SellerReceiptNo = i.Seller == null ? null : i.Seller.ReceiptNo })
                .ToListAsync(ct);
            return rows
                .GroupBy(i => (i.TrackCode ?? "", i.No!))
                .ToDictionary(g => g.Key, g => g.Select(i => new InvoiceKey(i.InvoiceID, i.InvoiceDate, i.SellerReceiptNo)).ToList());
        }

        private static int? MatchInvoice(Dictionary<(string, string), List<InvoiceKey>> lookup, PortableInvoiceRef r)
        {
            if (string.IsNullOrWhiteSpace(r.No) || !lookup.TryGetValue((r.TrackCode ?? "", r.No), out var list))
                return null;
            var period = PeriodKey(r.InvoiceDate);
            var matched = list.Where(i => PeriodKey(i.InvoiceDate) == period).ToList();
            if (matched.Count > 1 && !string.IsNullOrEmpty(r.SellerReceiptNo))
                matched = matched.Where(i => i.SellerReceiptNo == r.SellerReceiptNo).ToList();
            return matched.Count == 1 ? matched[0].InvoiceID : null;
        }

        private async Task<Dictionary<(int, short), int>> LoadProductItemLookupAsync(IEnumerable<int> invoiceIds, CancellationToken ct)
        {
            var ids = invoiceIds.Distinct().ToList();
            if (ids.Count == 0) return [];
            var rows = await db.InvoiceItem.AsNoTracking()
                .Where(i => ids.Contains(i.InvoiceID))
                .SelectMany(i => i.Product.SelectMany(p => p.InvoiceProductItem
                    .Where(t => t.No != null)
                    .Select(t => new { i.InvoiceID, No = t.No!.Value, t.ItemID })))
                .ToListAsync(ct);
            var lookup = new Dictionary<(int, short), int>();
            foreach (var t in rows)
                lookup.TryAdd((t.InvoiceID, t.No), t.ItemID);
            return lookup;
        }

        #endregion

        private static async IAsyncEnumerable<List<T>> Chunk<T>(IAsyncEnumerable<T> source, int size, [EnumeratorCancellation] CancellationToken ct)
        {
            var batch = new List<T>(size);
            await foreach (var item in source.WithCancellation(ct))
            {
                batch.Add(item);
                if (batch.Count >= size)
                {
                    yield return batch;
                    batch = new List<T>(size);
                }
            }
            if (batch.Count > 0) yield return batch;
        }
    }
}
