using System.Collections.Generic;
using ModelCore.Resource;
using ModelCore.Schema.EIVO;

#nullable enable annotations

namespace ModelCore.Helper.Custom
{
    /// <summary>
    /// Triumph 開立發票 CSV（規格 v7 第 4.1 節，依 BTB207W 格式調整）轉 <see cref="InvoiceRoot"/>。
    /// 第 2、3 欄為 SAP 單據號碼與日期；發票號碼、發票日期時間由加值中心自動配號時產生，此處留空。
    /// </summary>
    public class TriumphInvoiceCsvParser : TriumphCsvParserBase<InvoiceRoot, InvoiceRootInvoice>
    {
        public const int MaxDetailCount = 999;

        // M 列欄位（0 起算 = 規格欄序 - 1）
        private const int M_DataId = 1, M_DataDate = 2, M_InvoiceType = 3, M_BuyerId = 4, M_BuyerName = 5, M_BuyerAddress = 6,
            M_TaxType = 7, M_TaxRate = 8, M_SalesAmount = 9, M_TaxAmount = 10, M_TotalAmount = 11,
            M_CustomsClearanceMark = 12, M_BondedAreaConfirm = 13, M_MainRemark = 14, M_ZeroTaxRateReason = 15,
            M_RelateNumber = 16, M_CustomerNumber = 17, M_RoleRemark = 18, M_GroupMark = 19, M_ExchangeRate = 20,
            M_Currency = 21, M_Indicator = 22;

        // D 列欄位
        private const int D_Description = 1, D_Quantity = 2, D_UnitPrice = 3, D_Amount = 4, D_Remark = 5, D_Unit = 6, D_RelateNumber = 7;

        private readonly List<InvoiceRootInvoiceInvoiceItem> _details = new List<InvoiceRootInvoiceInvoiceItem>();

        protected override string ExpectedOperationType => string.Empty;

        protected override InvoiceRootInvoice? BuildMaster(TriumphCsvRow row, TriumphCsvRecord<InvoiceRootInvoice> record)
        {
            _details.Clear();

            string? dataId = ReadDataId(row, M_DataId, record);
            string? dataDate = FormatDate(row.Date(M_DataDate, "SAP單據日期", true, "yyyyMMdd", DateFormat, DateTimeFormat));
            string? invoiceType = row.Text(M_InvoiceType, "發票類別", 2, required: true);
            string? buyerId = row.Text(M_BuyerId, "買方統一編號", 10, required: true);
            string? buyerName = row.Text(M_BuyerName, "買方公司名稱", 60, required: true);
            string? buyerAddress = row.Text(M_BuyerAddress, "買方公司地址", 100);
            byte? taxType = row.Code(M_TaxType, "課稅別", true, 1, 2, 3, 4);
            decimal? taxRate = row.Decimal(M_TaxRate, "稅率", required: true, maxIntegerDigits: 2, maxFractionDigits: 4);
            decimal? salesAmount = row.Decimal(M_SalesAmount, "銷售額合計", required: true, maxFractionDigits: 0);
            decimal? taxAmount = row.Decimal(M_TaxAmount, "營業稅額", required: true, maxFractionDigits: 0);
            decimal? totalAmount = row.Decimal(M_TotalAmount, "總計", required: true, maxFractionDigits: 0);
            byte? customsClearanceMark = row.Code(M_CustomsClearanceMark, "通關方式註記", false, 1, 2);
            byte? bondedAreaConfirm = row.Code(M_BondedAreaConfirm, "買受人簽署適用零稅率註記", false, 1, 2, 3, 4);
            string? mainRemark = row.Text(M_MainRemark, "總備註", 200);
            string? customerNumber = row.Text(M_CustomerNumber, "買方客戶編號", 20);
            string? currency = row.Text(M_Currency, "幣別", 3);
            string? indicator = ReadIndicator(row, M_Indicator, record);

            Keep(record, "ZeroTaxRateReason", row.Text(M_ZeroTaxRateReason, "零稅率原因", 2));
            Keep(record, "RelateNumber", row.Text(M_RelateNumber, "相關號碼", 20));
            Keep(record, "RoleRemark", row.Text(M_RoleRemark, "營業人角色註記", 40));
            Keep(record, "GroupMark", row.Text(M_GroupMark, "彙開註記", 1));
            decimal? exchangeRate = row.Decimal(M_ExchangeRate, "匯率", maxIntegerDigits: 8, maxFractionDigits: 4);
            Keep(record, "ExchangeRate", exchangeRate?.ToString(System.Globalization.CultureInfo.InvariantCulture));

            if (record.Errors.Count > 0)
            {
                return null;
            }

            var invoice = new InvoiceRootInvoice
            {
                // 發票號碼、發票日期時間由加值中心配發
                InvoiceNumber = null,
                InvoiceDate = null,
                InvoiceTime = null,
                DataNumber = dataId,
                DataDate = dataDate,
                SellerId = Result.HeaderId,
                InvoiceType = invoiceType,
                BuyerId = buyerId,
                BuyerName = buyerName,
                Address = buyerAddress,
                DonateMark = "0",
                PrintMark = "Y",
                TaxType = taxType!.Value,
                TaxRate = taxRate!.Value >= 1 ? taxRate.Value / 100m : taxRate.Value,
                TaxRateSpecified = true,
                TaxAmount = taxAmount!.Value,
                TotalAmount = totalAmount!.Value,
                CustomsClearanceMark = customsClearanceMark,
                CustomsClearanceMarkSpecified = customsClearanceMark.HasValue,
                BondedAreaConfirm = bondedAreaConfirm,
                MainRemark = mainRemark,
                CustomerID = customerNumber,
                Currency = currency,
                // 分流註記存入自訂欄位，經 InvoiceItemExtension.ProjectNo 落地，供後續分流（例如 OT 不送財政部）判斷
                CustomerDefined = new InvoiceRootInvoiceCustomerDefined { ProjectNo = indicator },
                LineNo = record.Index,
                LineNoSpecified = true,
            };

            // 銷售額依課稅別分配（規格「本系統自行產生之欄位」）；4（應稅特種）比照應稅列入應稅銷售額
            invoice.SalesAmount = taxType == 1 || taxType == 4 ? salesAmount!.Value : 0m;
            invoice.ZeroTaxSalesAmount = taxType == 2 ? salesAmount!.Value : 0m;
            invoice.ZeroTaxSalesAmountSpecified = true;
            invoice.FreeTaxSalesAmount = taxType == 3 ? salesAmount!.Value : 0m;
            invoice.FreeTaxSalesAmountSpecified = true;

            return invoice;
        }

        protected override void AddDetail(TriumphCsvRow row, TriumphCsvRecord<InvoiceRootInvoice> record)
        {
            int errorCount = record.Errors.Count;

            string? description = row.Text(D_Description, "發票品名", 256, required: true);
            decimal? quantity = row.Decimal(D_Quantity, "發票數量", required: true, allowNegative: true);
            decimal? unitPrice = row.Decimal(D_UnitPrice, "發票單價", required: true, allowNegative: true);
            decimal? amount = row.Decimal(D_Amount, "發票金額", required: true, allowNegative: true);
            string? remark = row.Text(D_Remark, "單一欄位備註", 40);
            string? unit = row.Text(D_Unit, "單位", 6);
            string? relateNumber = row.Text(D_RelateNumber, "相關號碼", 20);

            if (_details.Count >= MaxDetailCount)
            {
                row.AddError($"每張發票之明細限制{MaxDetailCount}筆");
                return;
            }

            short sequenceNumber = (short)(_details.Count + 1);
            Keep(record, $"InvoiceItem[{sequenceNumber}].RelateNumber", relateNumber);

            if (record.Errors.Count > errorCount || record.Item == null)
            {
                // 仍計入序號，讓後續明細的錯誤訊息序號正確
                _details.Add(new InvoiceRootInvoiceInvoiceItem { SequenceNumber = sequenceNumber });
                return;
            }

            _details.Add(new InvoiceRootInvoiceInvoiceItem
            {
                Description = description,
                Quantity = quantity!.Value,
                UnitPrice = unitPrice!.Value,
                Amount = amount!.Value,
                Remark = remark,
                Unit = unit,
                SequenceNumber = sequenceNumber,
                // 明細課稅別沿用主檔
                TaxType = record.Item.TaxType,
                TaxTypeSpecified = true,
            });
        }

        protected override void CompleteMaster(TriumphCsvRecord<InvoiceRootInvoice> record)
        {
            if (_details.Count == 0)
            {
                record.Errors.Add($"第{record.LineNumber}列：{MessageResources.InvalidInvoiceDetails}");
            }

            if (record.Errors.Count > 0)
            {
                record.Item = null;
            }
            else if (record.Item != null)
            {
                record.Item.InvoiceItem = _details.ToArray();
            }

            _details.Clear();
        }

        protected override InvoiceRoot BuildRoot(InvoiceRootInvoice[] items)
        {
            return new InvoiceRoot { Invoice = items };
        }

        public static TriumphCsvParseResult<InvoiceRoot, InvoiceRootInvoice> ParseFile(string fileName)
        {
            return new TriumphInvoiceCsvParser().Parse(fileName);
        }
    }
}
