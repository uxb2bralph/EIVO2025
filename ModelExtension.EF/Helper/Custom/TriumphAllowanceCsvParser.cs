using System.Collections.Generic;
using ModelCore.Schema.EIVO;

#nullable enable annotations

namespace ModelCore.Helper.Custom
{
    /// <summary>
    /// Triumph 折讓 CSV（規格 v7 第 4.3 節，依 BTB210W 格式擴充）轉 <see cref="AllowanceRoot"/>。
    /// M 列第 14 欄 INDICATOR、第 15 欄 Data_ID（當次 SAP 貸項（Credit Memo）單號）寫入擴充欄位
    /// <see cref="AllowanceRootAllowance.Indicator"/>、<see cref="AllowanceRootAllowance.OrderNo"/>，
    /// 最後存入 InvoiceAllowance.Indicator／OrderNo。
    /// Data_ID 不寫入 <see cref="AllowanceRootAllowance.DataNumber"/>，因為該欄在共用流程中是「原發票單據號碼」，用來反查原發票。
    /// D 列第 10 欄原 SAP 單據號碼則寫入 <see cref="AllowanceRootAllowanceAllowanceItem.OriginalDataNumber"/>（語意相同）。
    /// </summary>
    public class TriumphAllowanceCsvParser : TriumphCsvParserBase<AllowanceRoot, AllowanceRootAllowance>
    {
        public const int MaxDetailCount = 999;

        /// <summary>MIG 折讓種類：2 = 賣方開立折讓證明單。</summary>
        public const byte SellerIssuedAllowanceType = 2;

        // M 列欄位（0 起算 = 規格欄序 - 1）
        private const int M_AllowanceNumber = 1, M_AllowanceDate = 2, M_BuyerId = 3, M_BuyerName = 4, M_BuyerAddress = 5,
            M_SellerId = 6, M_SellerName = 7, M_SellerAddress = 8, M_TaxAmount = 9, M_TotalAmount = 10,
            M_OriginalInvoiceBuyerId = 11, M_OriginalInvoiceSellerId = 12, M_Indicator = 13, M_DataId = 14;

        // D 列欄位
        private const int D_OriginalDescription = 1, D_OriginalInvoiceNumber = 2, D_OriginalInvoiceDate = 3, D_Quantity = 4,
            D_UnitPrice = 5, D_Amount = 6, D_Tax = 7, D_TaxType = 8, D_OriginalDataNumber = 9;

        private readonly List<AllowanceRootAllowanceAllowanceItem> _details = new List<AllowanceRootAllowanceAllowanceItem>();

        protected override string ExpectedOperationType => "CRE_ALW";

        protected override string HeaderIdName => "上傳者統一編號";

        protected override AllowanceRootAllowance? BuildMaster(TriumphCsvRow row, TriumphCsvRecord<AllowanceRootAllowance> record)
        {
            _details.Clear();

            string? allowanceNumber = row.Text(M_AllowanceNumber, "折讓證明單號碼", 16, required: true);
            string? allowanceDate = FormatDate(row.Date(M_AllowanceDate, "折讓證明單日期", true, DateFormat));
            string? buyerId = row.Text(M_BuyerId, "買方統一編號", 10, required: true);
            string? buyerName = row.Text(M_BuyerName, "買方公司名稱", 60, required: true);
            Keep(record, "BuyerAddress", row.Text(M_BuyerAddress, "買方公司地址", 100));
            string? sellerId = row.Text(M_SellerId, "賣方統一編號", 8, required: true);
            string? sellerName = row.Text(M_SellerName, "賣方公司名稱", 60, required: true);
            Keep(record, "SellerAddress", row.Text(M_SellerAddress, "賣方公司地址", 100, required: true));
            decimal? taxAmount = row.Decimal(M_TaxAmount, "營業稅額合計", required: true, maxIntegerDigits: 20, maxFractionDigits: 0);
            decimal? totalAmount = row.Decimal(M_TotalAmount, "金額合計", required: true, maxIntegerDigits: 20, maxFractionDigits: 0);
            Keep(record, "OriginalInvoiceBuyerId", row.Text(M_OriginalInvoiceBuyerId, "原始發票買方統編", 8));
            Keep(record, "OriginalInvoiceSellerId", row.Text(M_OriginalInvoiceSellerId, "原始發票賣方統編", 8));
            string? indicator = ReadIndicator(row, M_Indicator, record);
            string? dataId = ReadDataId(row, M_DataId, record);

            if (record.Errors.Count > 0)
            {
                return null;
            }

            return new AllowanceRootAllowance
            {
                AllowanceNumber = allowanceNumber,
                AllowanceDate = allowanceDate,
                BuyerId = buyerId,
                BuyerName = buyerName,
                SellerId = sellerId,
                SellerName = sellerName,
                AllowanceType = SellerIssuedAllowanceType,
                TaxAmount = taxAmount!.Value,
                TotalAmount = totalAmount!.Value,
                // 存入 InvoiceAllowance.Indicator／OrderNo
                Indicator = indicator,
                OrderNo = dataId,
                LineNo = record.Index,
                LineNoSpecified = true,
            };
        }

        protected override void AddDetail(TriumphCsvRow row, TriumphCsvRecord<AllowanceRootAllowance> record)
        {
            int errorCount = record.Errors.Count;

            string? description = row.Text(D_OriginalDescription, "發票品名", 256, required: true);
            string? originalDataNumber = row.Text(D_OriginalDataNumber, "原SAP單據號碼", 20);
            // 有原 SAP 單據號碼時，原發票號碼與日期可留空，由加值中心反查（待 D05 確認）
            bool invoiceRequired = originalDataNumber == null;
            string? invoiceNumber = row.Text(D_OriginalInvoiceNumber, "發票號碼", 10, required: invoiceRequired);
            string? invoiceDate = FormatDate(row.Date(D_OriginalInvoiceDate, "發票日期", invoiceRequired || invoiceNumber != null, DateFormat));
            decimal? quantity = row.Decimal(D_Quantity, "發票數量", required: true, maxFractionDigits: 4);
            decimal? unitPrice = row.Decimal(D_UnitPrice, "發票單價", required: true, maxFractionDigits: 4);
            decimal? amount = row.Decimal(D_Amount, "發票金額", required: true, maxFractionDigits: 4);
            decimal? tax = row.Decimal(D_Tax, "營業稅額", required: true, maxFractionDigits: 0);
            // 4（應稅特種）規格標示暫不開放
            byte? taxType = row.Code(D_TaxType, "課稅別", true, 1, 2, 3);

            if (_details.Count >= MaxDetailCount)
            {
                row.AddError($"每張折讓證明單之明細限制{MaxDetailCount}筆");
                return;
            }

            short sequenceNumber = (short)(_details.Count + 1);

            if (record.Errors.Count > errorCount || record.Item == null)
            {
                _details.Add(new AllowanceRootAllowanceAllowanceItem { AllowanceSequenceNumber = sequenceNumber });
                return;
            }

            _details.Add(new AllowanceRootAllowanceAllowanceItem
            {
                OriginalDescription = description,
                OriginalInvoiceNumber = invoiceNumber,
                OriginalInvoiceDate = invoiceDate,
                OriginalDataNumber = originalDataNumber,
                Quantity = quantity!.Value,
                UnitPrice = unitPrice!.Value,
                Amount = amount!.Value,
                Tax = tax!.Value,
                TaxType = taxType!.Value,
                AllowanceSequenceNumber = sequenceNumber,
            });
        }

        protected override void CompleteMaster(TriumphCsvRecord<AllowanceRootAllowance> record)
        {
            if (_details.Count == 0)
            {
                record.Errors.Add($"第{record.LineNumber}列：折讓證明單須有一筆以上明細(D)列");
            }

            if (record.Errors.Count > 0)
            {
                record.Item = null;
            }
            else if (record.Item != null)
            {
                record.Item.AllowanceItem = _details.ToArray();
            }

            _details.Clear();
        }

        protected override AllowanceRoot BuildRoot(AllowanceRootAllowance[] items)
        {
            return new AllowanceRoot { Allowance = items };
        }

        public static TriumphCsvParseResult<AllowanceRoot, AllowanceRootAllowance> ParseFile(string fileName)
        {
            return new TriumphAllowanceCsvParser().Parse(fileName);
        }
    }
}
