using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;

namespace WebHome.Helper
{
    /// <summary>
    /// 發票媒體申報檔（財政部固定長度 80 碼格式）產生器。
    /// 原本寫在 ~/Views/InvoiceQuery/InquireInvoiceMedia.cshtml 直接輸出到 Response，
    /// 改為背景作業產檔，故抽出為可寫入任意 <see cref="TextWriter"/> 的共用邏輯。
    /// </summary>
    public class TaxMediaReportWriter
    {
        private readonly TextWriter _output;
        private readonly TaxMediaQueryViewModel _viewModel;
        private int idx = 1;

        public TaxMediaReportWriter(TextWriter output, TaxMediaQueryViewModel viewModel)
        {
            _output = output;
            _viewModel = viewModel;
        }

        /// <summary>
        /// 依序輸出發票（格式代號 35）與折讓（格式代號 33）資料。
        /// </summary>
        public void Write(IEnumerable<InvoiceItem> invoices, IEnumerable<InvoiceAllowance> allowances)
        {
            WriteInvoices(invoices);
            WriteAllowances(allowances);
        }

        void WriteInvoices(IEnumerable<InvoiceItem> invoices)
        {
            if (invoices == null)
            {
                return;
            }

            decimal? taxFreeAmt = null;
            foreach (var item in invoices)
            {
                if (item.InvoiceCancellation == null)
                {
                    if (item.InvoiceAmountType?.TaxType == (byte)Naming.TaxTypeDefinition.混合稅率)
                    {
                        writeInvoiceItem(item, ref taxFreeAmt, Naming.TaxTypeDefinition.混合稅率);
                        if (taxFreeAmt > 0)
                        {
                            writeInvoiceItem(item, ref taxFreeAmt, Naming.TaxTypeDefinition.免稅);
                        }
                    }
                    else
                    {
                        writeInvoiceItem(item, ref taxFreeAmt);
                    }
                }
                else
                {
                    _output.Write("35");     //	格式代號	X(002)	1	2
                    _output.Write(String.Format("{0,9}", _viewModel.TaxNo));       //	申報營業人稅籍編號	X(009)	3	11
                    _output.Write(String.Format("{0:d7}", idx++));       //	流水號	X(007)	12	18
                    _output.Write(String.Format("{0:d3}", item.InvoiceDate!.Value.Year - 1911));       //	資料所屬年度	9(003)	19	20
                    _output.Write(String.Format("{0:MM}", item.InvoiceDate));       //	資料所屬月份	9(002)	21	22
                    _output.Write(String.Format("{0,8}", ""));       //	買受人統一編號	X(008)	23	30
                    _output.Write(item.InvoiceSeller!.ReceiptNo);       //	銷售人統一編號	X(008)	31	38
                    _output.Write(item.TrackCode);       //	發票字軌	X(002)	39	40
                    _output.Write(item.No?.Replace("*", ""));       //	發票(起)號碼	9(008)	41	48
                    _output.Write("000000000000");       //	銷售金額	9(012)	49	60
                    _output.Write("F");       //	課稅別	X(001)	61	61
                    _output.Write("0000000000");       //	營業稅額	9(010)	62	71
                    _output.Write(" ");       //	扣抵代號	X(001)	72	72
                    _output.Write("     ");       //	空白	X(005)	73	77
                    _output.Write(" ");       //	特種稅額稅率	X(001)	78	78
                    _output.Write(" ");       //	彙加註記	X(001)	79	79
                    _output.WriteLine(" ");       //	通關方式註記	X(001)	80	80
                }
            }
        }

        void WriteAllowances(IEnumerable<InvoiceAllowance> allowances)
        {
            if (allowances == null)
            {
                return;
            }

            //原本於 IQueryable 上 GroupBy 實體再取 First()，EF Core 無法翻譯；
            //折讓資料量小，改為載入後於記憶體內依原發票號碼彙總。
            var details = allowances
                .SelectMany(a => a.InvoiceAllowanceDetails, (a, d) => new { Allowance = a, Detail = d })
                .GroupBy(x => x.Detail.InvoiceNo);

            foreach (var item in details)
            {
                var allowance = item.First().Allowance;
                _output.Write("33");     //	格式代號	X(002)	1	2
                _output.Write(String.Format("{0,9}", _viewModel.TaxNo));       //	申報營業人稅籍編號	X(009)	3	11
                _output.Write(String.Format("{0:d7}", idx++));       //	流水號	X(007)	12	18
                _output.Write(String.Format("{0:d3}", allowance.AllowanceDate!.Value.Year - 1911));       //	資料所屬年度	9(003)	19	20
                _output.Write(String.Format("{0:MM}", allowance.AllowanceDate));       //	資料所屬月份	9(002)	21	22
                _output.Write(String.Format("{0,8}", allowance.InvoiceAllowanceBuyer!.IsB2C() ? "" : allowance.InvoiceAllowanceBuyer.ReceiptNo));       //	買受人統一編號	X(008)	23	30
                _output.Write(allowance.InvoiceAllowanceSeller!.ReceiptNo);       //	銷售人統一編號	X(008)	31	38
                _output.Write(item.Key);       //	發票字軌	X(002)	39	40
                writeAmount(item.Select(x => x.Detail));
                _output.Write(" ");       //	扣抵代號	X(001)	72	72
                _output.Write("     ");       //	空白	X(005)	73	77
                _output.Write(" ");       //	特種稅額稅率	X(001)	78	78
                _output.Write(" ");       //	彙加註記	X(001)	79	79
                _output.WriteLine(" ");       //	通關方式註記	X(001)	80	80
            }
        }

        void writeInvoiceItem(InvoiceItem item, ref decimal? taxFreeAmt, Naming.TaxTypeDefinition? forTax = null)
        {
            _output.Write("35");     //	格式代號	X(002)	1	2
            _output.Write(String.Format("{0,9}", _viewModel.TaxNo));       //	申報營業人稅籍編號	X(009)	3	11
            _output.Write(String.Format("{0:d7}", idx++));       //	流水號	X(007)	12	18
            _output.Write(String.Format("{0:d3}", item.InvoiceDate!.Value.Year - 1911));       //	資料所屬年度	9(003)	19	20
            _output.Write(String.Format("{0:MM}", item.InvoiceDate));       //	資料所屬月份	9(002)	21	22
            _output.Write(String.Format("{0,8}", item.InvoiceBuyer!.IsB2C() ? "" : item.InvoiceBuyer.ReceiptNo));       //	買受人統一編號	X(008)	23	30
            _output.Write(item.InvoiceSeller!.ReceiptNo);       //	銷售人統一編號	X(008)	31	38
            _output.Write(item.TrackCode);       //	發票字軌	X(002)	39	40
            _output.Write(item.No?.Replace("*", ""));       //	發票(起)號碼	9(008)	41	48
            writeAmount(item, ref taxFreeAmt, forTax);

            _output.Write(" ");       //	扣抵代號	X(001)	72	72
            _output.Write("     ");       //	空白	X(005)	73	77
            _output.Write(" ");       //	特種稅額稅率	X(001)	78	78
            _output.Write(" ");       //	彙加註記	X(001)	79	79
            _output.WriteLine(" ");       //	通關方式註記	X(001)	80	80
        }

        void writeAmount(InvoiceItem item, ref decimal? taxFreeAmt, Naming.TaxTypeDefinition? forTax = null)
        {
            if (forTax.HasValue)
            {
                if (forTax == Naming.TaxTypeDefinition.混合稅率)
                {
                    if (item.InvoiceBuyer!.IsB2C())
                    {
                        if (_viewModel.AdjustTax == true)
                        {
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType!.TotalAmount));       //	銷售金額	9(012)	49	60
                            _output.Write(String.Format("{0,1}", (int)Naming.TaxTypeDefinition.應稅));       //	課稅別	X(001)	61	61
                            _output.Write("0000000000");       //	營業稅額	9(010)	62	71
                        }
                        else
                        {
                            taxFreeAmt = item.InvoiceAmountType!.FreeTaxSalesAmount ?? 0;
                            if (taxFreeAmt < 0)
                            {
                                taxFreeAmt = 0;
                            }
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType.TotalAmount - taxFreeAmt));       //	銷售金額	9(012)	49	60
                            _output.Write(String.Format("{0,1}", (int)Naming.TaxTypeDefinition.應稅));       //	課稅別	X(001)	61	61
                            _output.Write("0000000000");       //	營業稅額	9(010)	62	71
                        }
                    }
                    else
                    {
                        if (_viewModel.AdjustTax == true)
                        {
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType!.SalesAmount));       //	銷售金額	9(012)	49	60
                            _output.Write(String.Format("{0,1}", (int)Naming.TaxTypeDefinition.應稅));       //	課稅別	X(001)	61	61
                            _output.Write(String.Format("{0:0000000000}", item.InvoiceAmountType.SalesAmount * 0.05m));       //	營業稅額	9(010)	62	71
                        }
                        else
                        {
                            taxFreeAmt = item.InvoiceAmountType!.FreeTaxSalesAmount ?? 0;
                            if (taxFreeAmt < 0)
                            {
                                taxFreeAmt = 0;
                            }
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType.SalesAmount));       //	銷售金額	9(012)	49	60
                            _output.Write(String.Format("{0,1}", (int)Naming.TaxTypeDefinition.應稅));       //	課稅別	X(001)	61	61
                            _output.Write(String.Format("{0:0000000000}", item.InvoiceAmountType.TaxAmount));       //	營業稅額	9(010)	62	71
                        }
                    }
                }
                else if (forTax == Naming.TaxTypeDefinition.免稅)
                {
                    _output.Write(String.Format("{0:000000000000}", taxFreeAmt));       //	銷售金額	9(012)	49	60
                    _output.Write(String.Format("{0,1}", (int)forTax));       //	課稅別	X(001)	61	61
                    _output.Write("0000000000");       //	營業稅額	9(010)	62	71
                }
            }
            else
            {
                if (item.InvoiceBuyer!.IsB2C())
                {
                    _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType!.TotalAmount));       //	銷售金額	9(012)	49	60
                    _output.Write(String.Format("{0,1}", item.InvoiceAmountType.TaxType));       //	課稅別	X(001)	61	61
                    _output.Write("0000000000");       //	營業稅額	9(010)	62	71
                }
                else
                {
                    switch ((Naming.TaxTypeDefinition?)item.InvoiceAmountType!.TaxType)
                    {
                        case Naming.TaxTypeDefinition.應稅:
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType.SalesAmount ?? 0));       //	銷售金額	9(012)	49	60
                            break;
                        case Naming.TaxTypeDefinition.零稅率:
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType.ZeroTaxSalesAmount ?? 0));       //	銷售金額	9(012)	49	60
                            break;
                        case Naming.TaxTypeDefinition.免稅:
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType.FreeTaxSalesAmount ?? 0));       //	銷售金額	9(012)	49	60
                            break;
                        default:
                            _output.Write(String.Format("{0:000000000000}", item.InvoiceAmountType.TotalAmount ?? 0));       //	銷售金額	9(012)	49	60
                            break;
                    }
                    _output.Write(String.Format("{0,1}", item.InvoiceAmountType.TaxType));       //	課稅別	X(001)	61	61
                    _output.Write(String.Format("{0:0000000000}", item.InvoiceAmountType.TaxAmount ?? 0));       //	營業稅額	9(010)	62	71
                }
            }
        }

        void writeAmount(IEnumerable<InvoiceAllowanceItem> items)
        {
            _output.Write(String.Format("{0:000000000000}", items.Sum(a => a.Amount)));       //	銷售金額	9(012)	49	60
            _output.Write("1");       //	課稅別	X(001)	61	61
            _output.Write(String.Format("{0:0000000000}", items.Sum(a => a.Tax)));      //	營業稅額	9(010)	62	71
        }
    }
}
