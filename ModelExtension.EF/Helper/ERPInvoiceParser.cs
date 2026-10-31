using CsvHelper;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using CommonLib.Utility;
using System.Globalization;
using ModelCore.Locale;

namespace ModelCore.Helper
{
    public class ERPInvoiceParser
    {

        String[]? _seller = null;
        XElement? _root, _invoice = null;

        public Naming.InvoiceProcessType PreferredProcessType { get; set; } = Naming.InvoiceProcessType.F0401;

        // CDS_Document column index enum for CSV parsing
        private enum CSV_M
        {
            Code = 0,
            InvoiceNumber = 1,
            InvoiceDate = 2,
            InvoiceType = 3,
            BuyerId = 4,
            BuyerName = 5,
            BuyerAddress = 6,
            TaxType = 7,
            TaxRate = 8,
            SalesAmount = 9,
            TaxAmount = 10,
            TotalAmount = 11,
            CustomsClearanceMark = 12,
            BondedAreaConfirm = 13,
            MainRemark = 14,
            ZeroTaxRateReason = 15,
            RelatedNumber = 16,
            BuyerCustomerNumber = 17,
            BuyerRemark = 18,
            SummaryMark = 19,
            ExchangeRate = 20,
            Currency = 21
        }

        // CDS_Document detail column index enum for CSV parsing
        private enum CSV_D
        {
            Code = 0,
            Description = 1,
            Quantity = 2,
            UnitPrice = 3,
            Amount = 4,
            Remark = 5,
            Unit = 6,
            RelatedNumber = 7
        }

        // Seller column index enum for CSV parsing
        private enum CSV_H
        {
            Code = 0,
            SellerId = 1,
            SellerName = 2,
            SellerAddress = 3,
            SellerPhone = 4,
            InvoiceProcessType = 5
        }

        int CSV_H_Length = Enum.GetNames(typeof(CSV_H)).Length;
        int CSV_M_Length = Enum.GetNames(typeof(CSV_M)).Length;
        int CSV_D_Length = Enum.GetNames(typeof(CSV_D)).Length;

        String taxType = "1"; // Default tax type

        public XElement? ParseData(String fileName, Encoding encoding)
        {
            _seller = null;
            _root = _invoice = null;

            using (StreamReader sr = new StreamReader(fileName, encoding))
            {
                String[] column;
                String? line;
                int lineNo = 0;
                List<String> lines = new List<string>();
                // Read the file and display it line by line.
                while ((line = sr.ReadLine()) != null)
                {
                    lineNo++;
                    lines.Clear();
                    column = line.FromCsvLine(container: lines);
                    if (column == null || column.Length < 1)
                    {
                        continue;
                    }

                    switch (column[0].ToUpper())
                    {
                        case "H":
                            checkColumnCount(ref column, CSV_H_Length, lineNo, line);
                            _seller = column;
                            break;

                        case "M":
                            checkColumnCount(ref column, CSV_M_Length, lineNo, line);
                            buildInvoice(column, lineNo);
                            break;

                        case "D":
                            checkColumnCount(ref column, CSV_D_Length, lineNo, line);
                            buildInvoiceDetails(column);
                            break;
                    }
                }
            }

            return _root;
        }

        /// <summary>
        /// 檢查欄位數：不足時補齊；多出時若非全為空白，表示資料已錯位（常見原因為欄位內含逗號卻未以雙引號包覆），直接擲出例外中止處理。
        /// </summary>
        private static void checkColumnCount(ref String[] column, int expectedLength, int lineNo, String line)
        {
            if (column.Length < expectedLength)
            {
                Array.Resize(ref column, expectedLength);
                return;
            }

            if (column.Length > expectedLength)
            {
                // 容許行尾多餘分隔符號所產生的空白欄位
                for (int i = expectedLength; i < column.Length; i++)
                {
                    if (!String.IsNullOrWhiteSpace(column[i]))
                    {
                        throw new InvalidDataException(
                            $"第 {lineNo} 行({column[0]})欄位數不符，應為 {expectedLength} 欄，實得 {column.Length} 欄；資料可能因欄位內含逗號未以雙引號(\")包覆而整列錯位：\r\n{line}");
                    }
                }
                Array.Resize(ref column, expectedLength);
            }
        }

        /// <summary>
        /// 檢查僅接受 0~255 的旗標欄位(對應 XSD 的 unsignedByte)，避免錯位資料在伺服器端反序列化時才以難以辨識的訊息失敗。
        /// </summary>
        private static String? checkMarkValue(String? value, String fieldName, int lineNo)
        {
            if (value != null && !Byte.TryParse(value, out _))
            {
                throw new InvalidDataException($"第 {lineNo} 行 {fieldName} 值不正確:[{value}]，應為 0~255 之整數，資料可能已錯位。");
            }
            return value;
        }

        private void buildInvoice(string[] column, int lineNo)
        {
            if (_root == null)
            {
                _root = new XElement("InvoiceRoot");
                _root.Add(new XElement("ProcessType", PreferredProcessType.ToString()));
            }

            DateTime invoiceDate = DateTime.MaxValue;
            DateTime.TryParse(column[(int)CSV_M.InvoiceDate], out invoiceDate);
            taxType = column[(int)CSV_M.TaxType].GetEfficientString() ?? "1";

            _invoice = new XElement("Invoice",
                    new XElement("InvoiceNumber", column[(int)CSV_M.InvoiceNumber]),
                    new XElement("InvoiceDate", $"{invoiceDate:yyyy/MM/dd}"),
                    new XElement("InvoiceTime", $"{invoiceDate:HH:mm:ss}"),
                    new XElement("InvoiceType", column[(int)CSV_M.InvoiceType]),
                    new XElement("SellerId", _seller?[(int)CSV_H.SellerId]),
                    new XElement("BuyerId", column[(int)CSV_M.BuyerId]),
                    new XElement("BuyerName", column[(int)CSV_M.BuyerName]),
                    new XElement("Address", column[(int)CSV_M.BuyerAddress]),
                    new XElement("DonateMark", "0"),
                    new XElement("PrintMark", "Y"),
                    new XElement("TaxType", taxType),
                    new XElement("TaxRate", column[(int)CSV_M.TaxRate] == "5" ? "0.05" : column[(int)CSV_M.TaxRate]),
                    new XElement("SalesAmount", taxType == "1" || taxType == "4" ? column[(int)CSV_M.SalesAmount] : "0"),
                    new XElement("ZeroTaxSalesAmount", taxType == "2" ? column[(int)CSV_M.SalesAmount] : "0"),
                    new XElement("FreeTaxSalesAmount", taxType == "3" ? column[(int)CSV_M.SalesAmount] : "0"),
                    new XElement("TaxAmount", column[(int)CSV_M.TaxAmount]),
                    new XElement("TotalAmount", column[(int)CSV_M.TotalAmount]),
                    new XElement("CustomsClearanceMark", checkMarkValue(column[(int)CSV_M.CustomsClearanceMark].GetEfficientString(), "CustomsClearanceMark(通關方式)", lineNo)),
                    new XElement("BondedAreaConfirm", checkMarkValue(column[(int)CSV_M.BondedAreaConfirm].GetEfficientString(), "BondedAreaConfirm(保稅區註記)", lineNo)),
                    new XElement("BuyerMark", column[(int)CSV_M.BuyerRemark].GetEfficientString()),
                    new XElement("ZeroTaxRateReason", column[(int)CSV_M.ZeroTaxRateReason].GetEfficientString()),
                    new XElement("MainRemark", column[(int)CSV_M.MainRemark]));

            _root.Add(_invoice);
        }

        private void buildInvoiceDetails(string[] column)
        {
            if (_invoice == null)
            {
                return;
            }

            XElement item = new XElement("InvoiceItem",
                            new XElement("Description", column[(int)CSV_D.Description]),
                            new XElement("Quantity", column[(int)CSV_D.Quantity]),
                            new XElement("UnitPrice", column[(int)CSV_D.UnitPrice]),
                            new XElement("Amount", column[(int)CSV_D.Amount]),
                            new XElement("TaxType", taxType),
                            new XElement("Remark", column[(int)CSV_D.Remark]),
                            new XElement("Unit", column[(int)CSV_D.Unit]),
                            new XElement("RelatedNumber", column[(int)CSV_D.RelatedNumber])
            );

            _invoice.Add(item);
        }

        public static XElement? ConvertToXml(String csvFile, Encoding? encoding = null, Naming.InvoiceProcessType processType = Naming.InvoiceProcessType.F0401)
        {
            return (new ERPInvoiceParser() { PreferredProcessType = processType }).ParseData(csvFile, encoding ?? Encoding.UTF8);
        }
    }
}
