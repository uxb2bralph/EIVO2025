using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;


using ModelCore.DataEntity;
using ModelCore.Schema.EIVO;
using System.Text.RegularExpressions;
using ModelCore.Resource;
using System.Globalization;
using ModelCore.Locale;
using CommonLib.Utility;
using ModelCore.InvoiceManagement.ErrorHandle;
using CommonLib.Core.DataWork;

namespace ModelCore.InvoiceManagement.Validator
{
    public partial class BuyerAccountingAllowanceValidator : AllowanceRootAllowanceValidator
    {

        public BuyerAccountingAllowanceValidator(GenericDbContext<ApplicationDbContext> mgr, Organization owner) : base(mgr,owner)
        {

        }

        protected override Exception? CheckBusiness()
        {
            var exception = base.CheckBusiness();

            if (exception != null)
            {
                return exception;
            }

            if (_allowanceItem.BuyerId == null || !Regex.IsMatch(_allowanceItem.BuyerId, "^[0-9]{8}$"))
            {
                return new Exception(String.Format(MessageResources.InvalidBuyerId, _allowanceItem.BuyerId));
            }

            return null;
        }

        protected override Exception? CheckAllowanceItem()
        {
            _productItems = new List<InvoiceAllowanceItem>();

            //欲開立折讓金額(未稅)
            var amount = _allowanceItem.TotalAmount;
            if (amount <= 0)
            {
                return new Exception(String.Format(MessageResources.InvalidCostAmount, amount));
            }

            //AllowanceItem 可省略；有傳送時僅取首項的品名、單位及課稅別
            var firstItem = _allowanceItem.AllowanceItem?.FirstOrDefault();

            //可折讓金額 = 含稅金額 - 稅額 - 已折讓金額(InvoiceAllowanceAccounting 對應折讓品項金額合計)
            //已折讓金額排除 Status = 0 及已作廢折讓(作廢時不會更新 Status)
            //僅取發票序號及可折讓金額，於 SQL 端一次算出該買受人所有可折讓發票(新→舊)
            var candidates = models.GetTable<InvoiceItem>()
                    .Where(i => i.SellerID == _seller!.CompanyID)
                    .Where(i => i.InvoiceCancellation == null)
                    .Where(i => i.InvoiceBuyer != null && i.InvoiceBuyer.ReceiptNo == _allowanceItem.BuyerId)
                    .Where(i => i.InvoiceAmountType != null)
                    .Select(i => new
                    {
                        i.InvoiceID,
                        Remaining = (i.InvoiceAmountType!.TotalAmount ?? 0) - (i.InvoiceAmountType.TaxAmount ?? 0)
                            - (i.InvoiceAllowanceAccounting
                                .Where(a => a.Status == null || a.Status != 0)
                                .Where(a => !a.Item.Allowance.Any(x => x.InvoiceAllowanceCancellation != null))
                                .Sum(a => a.Item.Amount) ?? 0),
                    })
                    .Where(c => c.Remaining > 0)
                    .OrderByDescending(c => c.InvoiceID)
                    .ToList();

            //分配各發票折讓金額：有單張發票足以折讓時只折該張；否則依可折讓金額逐筆折讓，直到折讓金額為零
            var allocations = new List<(int InvoiceID, decimal Amount)>();
            var single = candidates.FirstOrDefault(c => c.Remaining >= amount);
            if (single != null)
            {
                allocations.Add((single.InvoiceID, amount));
            }
            else
            {
                var totalRemaining = candidates.Sum(c => c.Remaining);
                if (totalRemaining < amount)
                {
                    return new InvoiceNotFoundException(String.Format(MessageResources.InvalidAllowance_NoInvoiceData,
                        $"BuyerId={_allowanceItem.BuyerId}, TotalAmount={amount}, AllowableAmount={totalRemaining}"));
                }

                var left = amount;
                foreach (var c in candidates)
                {
                    var portion = Math.Min(c.Remaining, left);
                    allocations.Add((c.InvoiceID, portion));
                    left -= portion;
                    if (left == 0)
                    {
                        break;
                    }
                }
            }

            //稅額依各張折讓金額比例分攤，尾差歸入最後一筆，使明細稅額合計等於表頭稅額
            var taxLeft = _allowanceItem.TaxAmount;
            InvoiceItem? firstInvoice = null;
            for (int idx = 0; idx < allocations.Count; idx++)
            {
                var (invoiceID, portion) = allocations[idx];
                var originalInvoice = models.GetTable<InvoiceItem>().First(i => i.InvoiceID == invoiceID);
                firstInvoice ??= originalInvoice;

                var tax = idx == allocations.Count - 1
                    ? taxLeft
                    : Math.Round(_allowanceItem.TaxAmount * portion / amount, 0, MidpointRounding.AwayFromZero);
                taxLeft -= tax;

                //折讓日期不可早於原發票日期：早於時調整為發票次日（以日期比較，忽略發票時間部分）
                if (originalInvoice.InvoiceDate.HasValue && _allowanceDate < originalInvoice.InvoiceDate.Value.Date)
                {
                    _allowanceDate = originalInvoice.InvoiceDate.Value.Date.AddDays(1);
                }

                //原發票首筆品項
                var firstProduct = models.GetTable<InvoiceItem>()
                        .Where(i => i.InvoiceID == originalInvoice.InvoiceID)
                        .SelectMany(i => i.Product)
                        .OrderBy(p => p.ProductID)
                        .Select(p => new
                        {
                            p.Brief,
                            FirstItem = p.InvoiceProductItem.FirstOrDefault(),
                        })
                        .FirstOrDefault();

                var allowanceItem = new InvoiceAllowanceItem
                {
                    No = (short)(idx + 1),
                    InvoiceNo = $"{originalInvoice.TrackCode}{originalInvoice.No}",
                    InvoiceDate = originalInvoice.InvoiceDate,
                    OriginalSequenceNo = 1,
                    OriginalDescription = firstItem?.OriginalDescription.GetEfficientString() ?? firstProduct?.Brief,
                    Piece = 1,
                    PieceUnit = firstProduct?.FirstItem?.PieceUnit,
                    UnitCost = portion,
                    Amount = portion,
                    Tax = tax,
                    TaxType = originalInvoice.InvoiceAmountType?.TaxType,
                    ProductItemID = firstProduct?.FirstItem?.ItemID,
                };

                //折讓品項對應原發票的沖帳紀錄(Status = 1 有效)；ItemID 由 EF 於新增品項後回填
                allowanceItem.InvoiceAllowanceAccounting.Add(new InvoiceAllowanceAccounting
                {
                    InvoiceID = originalInvoice.InvoiceID,
                    Status = 1,
                });

                _productItems.Add(allowanceItem);
            }

            _newItem = new InvoiceAllowance() 
            {
                CDS_Document = new CDS_Document
                {
                    DocDate = DateTime.Now,
                    DocType = (int)Naming.DocumentTypeDefinition.E_Allowance,
                    ProcessType = (int)Naming.InvoiceProcessType.G0401,
                },
                AllowanceDate = _allowanceDate,
                IssueDate = _allowanceDate,
                AllowanceNumber = _allowanceItem.AllowanceNumber,
                AllowanceType = _allowanceItem.AllowanceType,
                BuyerId = _allowanceItem.BuyerId,
                SellerId = _allowanceItem.SellerId,
                TaxAmount = _allowanceItem.TaxAmount,
                TotalAmount = _allowanceItem.TotalAmount,
                CurrencyID = _currency?.CurrencyID,
                // 客製化擴充欄位（Triumph 折讓 CSV M 列第14、15欄）；其他來源為 null
                Indicator = _allowanceItem.Indicator.GetEfficientString(),
                OrderNo = _allowanceItem.OrderNo.GetEfficientString(),
                InvoiceAllowanceBuyer = new InvoiceAllowanceBuyer
                {
                    Name = _allowanceItem.BuyerName ?? firstInvoice!.InvoiceBuyer!.Name,
                    ReceiptNo = _allowanceItem.BuyerId,
                    CustomerID = firstInvoice!.InvoiceBuyer!.CustomerID,
                    ContactName = firstInvoice!.InvoiceBuyer!.ContactName,
                    CustomerName = firstInvoice!.InvoiceBuyer!.CustomerName
                },
                InvoiceAllowanceSeller = new InvoiceAllowanceSeller
                {
                    Name = _seller.CompanyName,
                    ReceiptNo = _seller.ReceiptNo,
                    Address = _seller.Addr,
                    ContactName = _seller.ContactName,
                    CustomerID = null,
                    CustomerName = _seller.CompanyName,
                    EMail = _seller.ContactEmail,
                    Fax = _seller.Fax,
                    Phone = _seller.Phone,
                    PersonInCharge = _seller.UndertakerName,
                    SellerID = _seller.CompanyID,
                }
            };

            _newItem.InvoiceAllowanceDetails.AddRange(_productItems);

            if (_owner != null)
            {
                _newItem.CDS_Document.DocumentOwner = new DocumentOwner
                {
                    OwnerID = _owner.CompanyID,
                };
            }

            return null;
        }
    }
}
