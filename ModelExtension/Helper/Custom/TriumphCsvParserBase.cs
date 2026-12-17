using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using ModelCore.Resource;

#nullable enable annotations

namespace ModelCore.Helper.Custom
{
    /// <summary>
    /// Triumph CSV 介面規格 v7 的 INDICATOR（分流註記，SAP KNB1-CESSION_KZ）。
    /// </summary>
    public static class TriumphIndicator
    {
        /// <summary>即時賣斷</summary>
        public const string CR = "CR";
        /// <summary>電商彙總</summary>
        public const string EC = "EC";
        /// <summary>寄售／百貨彙總</summary>
        public const string SU = "SU";
        /// <summary>特殊（三通路折讓，開立但不送財政部）</summary>
        public const string OT = "OT";
        /// <summary>不傳送</summary>
        public const string NO = "NO";

        public static readonly IReadOnlyCollection<string> All = new[] { CR, EC, SU, OT, NO };

        public static bool IsKnown(string? value) => value != null && All.Contains(value);
    }

    /// <summary>
    /// 一個 M 列（含其所屬 D 列）的解析結果。回覆檔依 <see cref="Index"/> 順序逐筆回覆。
    /// </summary>
    public class TriumphCsvRecord<TItem> where TItem : class
    {
        /// <summary>M 列在檔案中的順序（0 起算），回覆檔須依此順序。</summary>
        public int Index { get; internal set; }

        /// <summary>M 列在檔案中的列號（1 起算）。</summary>
        public long LineNumber { get; internal set; }

        /// <summary>SAP 單據號碼（Data_ID），回覆檔原樣回傳。</summary>
        public string? DataId { get; internal set; }

        /// <summary>分流註記。</summary>
        public string? Indicator { get; internal set; }

        /// <summary>對應之 schema 物件；格式錯誤時為 null。</summary>
        public TItem? Item { get; internal set; }

        /// <summary>本筆（含所屬 D 列）的格式錯誤。</summary>
        public List<string> Errors { get; } = new List<string>();

        /// <summary>規格有、但 schema 無對應欄位的資料（例如零稅率原因、匯率），供後續處理取用。</summary>
        public Dictionary<string, string> Extensions { get; } = new Dictionary<string, string>();

        public bool IsValid => Errors.Count == 0 && Item != null;
    }

    /// <summary>
    /// 一個 CSV 檔的解析結果。
    /// </summary>
    public class TriumphCsvParseResult<TRoot, TItem> where TItem : class where TRoot : class
    {
        /// <summary>H 列第 2 欄（賣方或上傳者／買方統一編號，依檔案種類而定）。</summary>
        public string? HeaderId { get; internal set; }

        /// <summary>只含格式正確之資料；整檔被拒時為 null。</summary>
        public TRoot? Root { get; internal set; }

        /// <summary>所有 M 列，順序與檔案相同。</summary>
        public List<TriumphCsvRecord<TItem>> Records { get; } = new List<TriumphCsvRecord<TItem>>();

        /// <summary>整檔層級的錯誤（例如非 UTF-8、Excel 檔、欄名列、缺 H 列）。</summary>
        public List<string> FileErrors { get; } = new List<string>();

        public bool IsFileRejected => FileErrors.Count > 0;

        public IEnumerable<TItem> ValidItems => Records.Where(r => r.IsValid).Select(r => r.Item!);

        /// <summary>由 schema 物件找回所屬 M 列。</summary>
        public TriumphCsvRecord<TItem>? FindRecord(TItem item) => Records.FirstOrDefault(r => ReferenceEquals(r.Item, item));
    }

    /// <summary>
    /// 單列欄位讀取與格式檢查。錯誤寫入所屬 M 列的 <see cref="TriumphCsvRecord{TItem}.Errors"/>。
    /// </summary>
    public sealed class TriumphCsvRow
    {
        private readonly string[] _fields;
        private readonly List<string> _errors;

        internal TriumphCsvRow(string[] fields, long lineNumber, List<string> errors)
        {
            _fields = fields;
            LineNumber = lineNumber;
            _errors = errors;
        }

        public long LineNumber { get; }

        public int Count => _fields.Length;

        public void AddError(int column, string name, string message)
        {
            _errors.Add($"第{LineNumber}列第{column + 1}欄 {name}：{message}");
        }

        public void AddError(string message)
        {
            _errors.Add($"第{LineNumber}列：{message}");
        }

        /// <summary>
        /// 讀取文字欄位。空字串視為 null；前後含空白時記錄錯誤（v7：欄位前後不得含空白）。
        /// </summary>
        public string? Text(int column, string name, int maxLength, bool required = false)
        {
            string? value = column < _fields.Length ? _fields[column] : null;

            if (value != null && value.Length > 0 && value.Trim().Length != value.Length)
            {
                AddError(column, name, "欄位前後不得含空白");
                value = value.Trim();
            }

            if (string.IsNullOrEmpty(value))
            {
                if (required)
                {
                    AddError(column, name, "為必填欄位");
                }
                return null;
            }

            if (value.Length > maxLength)
            {
                AddError(column, name, $"長度最多{maxLength}碼，傳送資料：{value}");
            }

            return value;
        }

        /// <summary>
        /// 讀取數值欄位。不接受千分位、貨幣符號、指數等符號（v7：數值欄位不得含千分位及小數點以外之符號）。
        /// </summary>
        public decimal? Decimal(int column, string name, bool required = false, bool allowNegative = false,
            int maxIntegerDigits = 12, int maxFractionDigits = 7)
        {
            string? text = Text(column, name, 40, required);
            if (text == null)
            {
                return null;
            }

            var styles = NumberStyles.AllowDecimalPoint | (allowNegative ? NumberStyles.AllowLeadingSign : NumberStyles.None);
            if (!decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out decimal value))
            {
                AddError(column, name, $"數值格式錯誤，傳送資料：{text}");
                return null;
            }

            string digits = text.TrimStart('-', '+');
            int dot = digits.IndexOf('.');
            int integerDigits = (dot < 0 ? digits : digits.Substring(0, dot)).TrimStart('0').Length;
            int fractionDigits = dot < 0 ? 0 : digits.Length - dot - 1;
            if (integerDigits > maxIntegerDigits || fractionDigits > maxFractionDigits)
            {
                AddError(column, name, $"數值最多整數{maxIntegerDigits}位、小數{maxFractionDigits}位，傳送資料：{text}");
                return null;
            }

            return value;
        }

        /// <summary>讀取代碼欄位，限定為 <paramref name="allowed"/> 中的值。</summary>
        public byte? Code(int column, string name, bool required, params byte[] allowed)
        {
            string? text = Text(column, name, 3, required);
            if (text == null)
            {
                return null;
            }

            if (!byte.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out byte value)
                || (allowed.Length > 0 && !allowed.Contains(value)))
            {
                AddError(column, name, $"代碼錯誤，限填 {string.Join("、", allowed)}，傳送資料：{text}");
                return null;
            }

            return value;
        }

        /// <summary>讀取日期欄位，只接受 <paramref name="formats"/> 列出的格式。</summary>
        public DateTime? Date(int column, string name, bool required, params string[] formats)
        {
            string? text = Text(column, name, 20, required);
            if (text == null)
            {
                return null;
            }

            if (!DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime value))
            {
                AddError(column, name, $"日期格式錯誤({string.Join(" 或 ", formats)})，傳送資料：{text}");
                return null;
            }

            return value;
        }
    }

    /// <summary>
    /// Triumph CSV 介面規格 v7 解析器的共用基底：檔案檢查、H/M/D 列分派、Data_ID 與 INDICATOR 檢查。
    /// 此系列僅供 Triumph 專屬通道使用；其他客戶仍使用 <see cref="ERPInvoiceParser"/> 等既有解析器。
    /// </summary>
    public abstract class TriumphCsvParserBase<TRoot, TItem> where TItem : class where TRoot : class
    {
        public const string DateFormat = "yyyy/MM/dd";
        public const string TimeFormat = "HH:mm:ss";
        public const string DateTimeFormat = "yyyy/MM/dd HH:mm:ss";

        private readonly HashSet<string> _dataIds = new HashSet<string>(StringComparer.Ordinal);

        protected TriumphCsvParseResult<TRoot, TItem> Result { get; private set; } = new TriumphCsvParseResult<TRoot, TItem>();

        /// <summary>H 列第 6 欄「發票作業類別」應有之值；開立發票為空白。</summary>
        protected abstract string ExpectedOperationType { get; }

        /// <summary>H 列第 2 欄的欄位名稱（用於錯誤訊息）。</summary>
        protected virtual string HeaderIdName => "賣方統一編號";

        /// <summary>由 M 列建立 schema 物件；有錯誤時可回傳 null。</summary>
        protected abstract TItem? BuildMaster(TriumphCsvRow row, TriumphCsvRecord<TItem> record);

        /// <summary>處理 D 列。預設不允許 D 列。</summary>
        protected virtual void AddDetail(TriumphCsvRow row, TriumphCsvRecord<TItem> record)
        {
            row.AddError("此檔案不應有明細(D)列");
        }

        /// <summary>M 列及其所屬 D 列都讀完後呼叫，用於組裝明細與檢查筆數。</summary>
        protected virtual void CompleteMaster(TriumphCsvRecord<TItem> record)
        {
        }

        protected abstract TRoot BuildRoot(TItem[] items);

        public TriumphCsvParseResult<TRoot, TItem> Parse(string fileName)
        {
            return Parse(File.ReadAllBytes(fileName));
        }

        public TriumphCsvParseResult<TRoot, TItem> Parse(Stream stream)
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return Parse(buffer.ToArray());
        }

        public TriumphCsvParseResult<TRoot, TItem> Parse(byte[] content)
        {
            Result = new TriumphCsvParseResult<TRoot, TItem>();
            _dataIds.Clear();

            string? text = DecodeContent(content);
            if (text != null)
            {
                ParseText(text);
            }

            if (!Result.IsFileRejected)
            {
                Result.Root = BuildRoot(Result.ValidItems.ToArray());
            }

            return Result;
        }

        private string? DecodeContent(byte[] content)
        {
            if (content.Length >= 4
                && ((content[0] == 0x50 && content[1] == 0x4B && content[2] == 0x03 && content[3] == 0x04)       // xlsx (zip)
                    || (content[0] == 0xD0 && content[1] == 0xCF && content[2] == 0x11 && content[3] == 0xE0)))  // xls (OLE)
            {
                Result.FileErrors.Add("檔案須為UTF-8純文字CSV，不得為Excel格式");
                return null;
            }

            try
            {
                string text = new UTF8Encoding(false, true).GetString(content);
                return text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;
            }
            catch (DecoderFallbackException)
            {
                Result.FileErrors.Add("檔案編碼須為UTF-8");
                return null;
            }
        }

        private void ParseText(string text)
        {
            var config = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HasHeaderRecord = false,
                IgnoreBlankLines = true,
                DetectColumnCountChanges = false,
                BadDataFound = args => Result.FileErrors.Add($"第{args.Context.Parser?.RawRow}列：CSV格式錯誤（引號不成對）"),
            };

            bool headerFound = false;
            TriumphCsvRecord<TItem>? current = null;

            using var reader = new StringReader(text);
            using var parser = new CsvParser(reader, config);

            while (parser.Read())
            {
                string[]? fields = parser.Record;
                long lineNumber = parser.RawRow;
                if (fields == null || fields.All(string.IsNullOrEmpty))
                {
                    continue;
                }

                switch (fields[0])
                {
                    case "H":
                        if (headerFound)
                        {
                            Result.FileErrors.Add($"第{lineNumber}列：表頭(H)列只能有一列");
                            break;
                        }
                        headerFound = true;
                        ReadHeader(fields, lineNumber);
                        break;

                    case "M":
                        if (!headerFound)
                        {
                            Result.FileErrors.Add($"第{lineNumber}列：缺少表頭(H)列，H列須為第一列");
                            return;
                        }
                        if (current != null)
                        {
                            CompleteMaster(current);
                        }
                        current = StartMaster(fields, lineNumber);
                        break;

                    case "D":
                        if (current == null)
                        {
                            Result.FileErrors.Add($"第{lineNumber}列：明細(D)列須接續於所屬之主檔(M)列之後");
                            break;
                        }
                        AddDetail(new TriumphCsvRow(fields, lineNumber, current.Errors), current);
                        break;

                    default:
                        Result.FileErrors.Add($"第{lineNumber}列：每列第一欄須為H、M或D（檔案不得含欄名列），傳送資料：{fields[0]}");
                        return;
                }
            }

            if (current != null)
            {
                CompleteMaster(current);
            }

            if (!headerFound)
            {
                Result.FileErrors.Add("缺少表頭(H)列");
            }
            else if (Result.Records.Count == 0)
            {
                Result.FileErrors.Add("檔案無任何主檔(M)列");
            }
        }

        private void ReadHeader(string[] fields, long lineNumber)
        {
            var errors = new List<string>();
            var row = new TriumphCsvRow(fields, lineNumber, errors);

            string? id = row.Text(1, HeaderIdName, 8, required: true);
            if (id != null && (id.Length != 8 || !id.All(char.IsDigit)))
            {
                row.AddError(1, HeaderIdName, $"須為8碼數字，傳送資料：{id}");
            }
            Result.HeaderId = id;

            string operationType = row.Text(5, "發票作業類別", 10) ?? string.Empty;
            if (operationType != ExpectedOperationType)
            {
                row.AddError(5, "發票作業類別",
                    ExpectedOperationType.Length == 0
                        ? $"開立發票請留空，傳送資料：{operationType}"
                        : $"須為{ExpectedOperationType}，傳送資料：{operationType}");
            }

            Result.FileErrors.AddRange(errors);
        }

        private TriumphCsvRecord<TItem> StartMaster(string[] fields, long lineNumber)
        {
            var record = new TriumphCsvRecord<TItem>
            {
                Index = Result.Records.Count,
                LineNumber = lineNumber,
            };
            Result.Records.Add(record);

            var row = new TriumphCsvRow(fields, lineNumber, record.Errors);
            record.Item = BuildMaster(row, record);
            return record;
        }

        /// <summary>讀取 SAP 單據號碼（Data_ID）：必填、最長20碼、同一檔案內不可重複。</summary>
        protected string? ReadDataId(TriumphCsvRow row, int column, TriumphCsvRecord<TItem> record)
        {
            string? dataId = row.Text(column, "SAP單據號碼", 20, required: true);
            if (dataId != null && !_dataIds.Add(dataId))
            {
                row.AddError(column, "SAP單據號碼", string.Format(MessageResources.AlertDataNumberDuplicated, dataId));
            }
            record.DataId = dataId;
            return dataId;
        }

        /// <summary>讀取 INDICATOR：必填，限 CR、EC、SU、OT、NO。未知值的處理方式待 SYSTEX 確認（C4），目前列為格式錯誤。</summary>
        protected string? ReadIndicator(TriumphCsvRow row, int column, TriumphCsvRecord<TItem> record)
        {
            string? indicator = row.Text(column, "分流註記(INDICATOR)", 2, required: true);
            if (indicator != null && !TriumphIndicator.IsKnown(indicator))
            {
                row.AddError(column, "分流註記(INDICATOR)", $"未知值，限填 {string.Join("、", TriumphIndicator.All)}，傳送資料：{indicator}");
            }
            record.Indicator = indicator;
            return indicator;
        }

        /// <summary>規格有、schema 無對應欄位者，非空白時存入 <see cref="TriumphCsvRecord{TItem}.Extensions"/>。</summary>
        protected static void Keep(TriumphCsvRecord<TItem> record, string key, string? value)
        {
            if (value != null)
            {
                record.Extensions[key] = value;
            }
        }

        /// <summary>讀取「日期 時間」欄位（例：2025/01/01 00:00:00），未填時間時為 00:00:00。</summary>
        protected static (string? Date, string? Time) ReadDateTime(TriumphCsvRow row, int column, string name)
        {
            DateTime? value = row.Date(column, name, true, DateTimeFormat, DateFormat);
            return value.HasValue
                ? (value.Value.ToString(DateFormat, CultureInfo.InvariantCulture), value.Value.ToString(TimeFormat, CultureInfo.InvariantCulture))
                : (null, null);
        }

        protected static string? FormatDate(DateTime? value)
        {
            return value?.ToString(DateFormat, CultureInfo.InvariantCulture);
        }
    }
}
