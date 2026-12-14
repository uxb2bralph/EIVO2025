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
    public partial class GooglePlayAllowanceValidator : AllowanceRootAllowanceValidator
    {

        public GooglePlayAllowanceValidator(GenericDbContext<ApplicationDbContext> mgr, Organization owner) : base(mgr,owner)
        {

        }

        public override Exception Validate(AllowanceRootAllowance dataItem)
        {
            _allowanceItem = dataItem;

            Exception ex;

            _seller = null;
            _newItem = null;
            
            if((ex = CheckBusiness()) != null)
            {
                return ex;
            }

            if((ex = CheckMandatoryFields()) != null)
            {
                return ex;
            }

            if((ex = CheckAllowanceItem()) != null)
            {
                return ex;
            }

            return null;
        }

        protected override Exception CheckBusiness()
        {
            _seller = models.GetTable<Organization>().Where(o => o.ReceiptNo == _allowanceItem.SellerId).FirstOrDefault();

            if (_seller == null)
            {
                return new Exception(String.Format(MessageResources.AlertInvalidSeller, _allowanceItem.SellerId));
            }

            if (_seller.CompanyID != _owner.CompanyID && !models.GetTable<InvoiceIssuerAgent>().Any(a => a.AgentID == _owner.CompanyID && a.IssuerID == _seller.CompanyID))
            {
                return new Exception(String.Format(MessageResources.AlertSellerSignature, _allowanceItem.SellerId));
            }

            //if (_allowanceItem.BuyerId == "0000000000")
            //{

            //}
            //else if (_allowanceItem.BuyerId == null || !Regex.IsMatch(_allowanceItem.BuyerId, "^[0-9]{8}$"))
            //{
            //    return new Exception(String.Format(MessageResources.InvalidBuyerId, _allowanceItem.BuyerId));
            //}
            //else if (_allowanceItem.BuyerName!=null && _allowanceItem.BuyerName.Length > 60)
            //{
            //    return new Exception(String.Format(MessageResources.AlertBuyerNameLength, _allowanceItem.BuyerName));
            //}

            return null;
        }

        protected override Exception CheckMandatoryFields()
        {
            _allowanceDate = default(DateTime);

            _allowanceItem.AllowanceNumber = _allowanceItem.AllowanceNumber.GetEfficientString();
            if (_allowanceItem.AllowanceNumber==null)
            {
                return new Exception(MessageResources.InvalidAllowanceNo);
            }

            //折讓證明單號碼
            //if (_allowanceItem.AllowanceNumber.Length > 16)
            //{
            //    return new Exception(String.Format(MessageResources.AlertAllowanceNoLength, _allowanceItem.AllowanceNumber));
            //}

            var currentItem = models.GetTable<InvoiceAllowance>().Where(a => a.AllowanceNumber == _allowanceItem.AllowanceNumber)
                        .Join(models.GetTable<InvoiceAllowanceSeller>().Where(s => s.SellerID == _seller.CompanyID),
                            a => a.AllowanceID, s => s.AllowanceID, (a, s) => a).FirstOrDefault();
            if (currentItem != null)
            {
                return new DuplicateAllowanceNumberException(String.Format(MessageResources.AlertAllowanceDuplicated, _allowanceItem.AllowanceNumber)) { CurrentAllowance = currentItem };
            }

            //折讓證明單日期
            if (String.IsNullOrEmpty(_allowanceItem.AllowanceDate))
            {
                return new Exception(MessageResources.InvalidAllowanceDate);
            }

            if (!DateTime.TryParseExact(_allowanceItem.AllowanceDate, "yyyy/MM/dd", CultureInfo.CurrentCulture, DateTimeStyles.None, out _allowanceDate))
            {
                return new Exception(String.Format(MessageResources.AlertAllowanceDateFormat, _allowanceItem.AllowanceDate));
            }

            //折讓種類
            if (_allowanceItem.AllowanceType != 1 && _allowanceItem.AllowanceType != 2)
            {
                return new Exception(String.Format(MessageResources.AlertAllowanceType, _allowanceItem.AllowanceType));
            }

            _allowanceItem.BuyerId = _allowanceItem.BuyerId.GetEfficientString() ?? "0000000000";

            _currency = null;
            if (!String.IsNullOrEmpty(_allowanceItem.Currency))
            {
                _currency = models.GetTable<CurrencyType>().Where(c => c.AbbrevName == _allowanceItem.Currency).FirstOrDefault();
                if (_currency == null)
                {
                    return new Exception($"Invalid currency code：{_allowanceItem.Currency}，TAG：<Currency/>");
                }
            }

            return null;
        }

        protected override Exception CheckAllowanceItem()
        {
            _productItems = new List<InvoiceAllowanceItem>();
            InvoiceItem? originalInvoice = null;

            // GoogleId 為比對原發票的依據；為 null 時 EF 會翻成 CustomerID IS NULL 而誤配其他買受人
            _allowanceItem.GoogleId = _allowanceItem.GoogleId.GetEfficientString();
            if (_allowanceItem.GoogleId == null)
            {
                return new Exception(MessageResources.AlertGoogleId);
            }

            if (_allowanceItem.AllowanceItem == null || _allowanceItem.AllowanceItem.Length == 0)
            {
                return new Exception("Allowance items not exist，TAG：<AllowanceItem/>");
            }

            // 於 SQL 端一次算出各原品項的可折讓餘額（排除已作廢折讓），再具現化，
            // 避免逐筆延遲載入 InvoiceAllowanceItem 的 N+1 以及與未關閉 reader 衝突
            var candidates = models.GetTable<InvoiceItem>().Where(i => i.InvoiceCancellation == null)
                    .Where(i => i.SellerID == _seller!.CompanyID)
                    .Where(b => b.InvoiceBuyer != null && b.InvoiceBuyer.CustomerID == _allowanceItem.GoogleId)
                    .SelectMany(d => d.Product.SelectMany(p => p.InvoiceProductItem
                        .Select(t => new
                        {
                            d.InvoiceID,
                            t.ProductID,
                            t.ItemID,
                            t.No,
                            Remaining = (t.CostAmount ?? 0)
                                - (t.InvoiceAllowanceItem
                                    .Where(a => a.Allowance.All(x => x.InvoiceAllowanceCancellation == null))
                                    .Sum(a => a.Amount) ?? 0),
                        })))
                    .OrderByDescending(c => c.ProductID)
                    .ThenBy(c => c.ItemID)
                    .ToList();

            // 本張折讓單內已分配到各原品項的金額（尚未存檔，DB 端餘額看不到）
            var allocated = new Dictionary<int, decimal>();
            var invoiceCache = new Dictionary<int, InvoiceItem>();

            _allowanceItem.TaxAmount = 0;
            _allowanceItem.TotalAmount = 0;
            foreach (var i in _allowanceItem.AllowanceItem)
            {
                //課稅別
                if (!Enum.IsDefined(typeof(Naming.TaxTypeDefinition), (int)i.TaxType))
                {
                    return new Exception(String.Format(MessageResources.AlertAllowance_TaxType, i.TaxType));
                }

                //折讓金額須大於 0；否則 Remaining >= Amount 對已折完的原品項也成立
                if (i.Amount <= 0)
                {
                    return new Exception(String.Format(MessageResources.InvalidCostAmount, i.Amount));
                }

                i.OriginalDescription = i.OriginalDescription.GetEfficientString();
                //依原品名比對（Brief == OriginalDescription）目前停用，僅依可折讓餘額挑選
                var prodItem = candidates.FirstOrDefault(c =>
                    c.Remaining - allocated.GetValueOrDefault(c.ItemID) >= i.Amount);

                if (prodItem == null)
                {
                    return new InvoiceNotFoundException(String.Format(MessageResources.InvalidAllowance_NoInvoiceData, i.OriginalDescription));
                }

                allocated[prodItem.ItemID] = allocated.GetValueOrDefault(prodItem.ItemID) + i.Amount;

                if (!invoiceCache.TryGetValue(prodItem.InvoiceID, out originalInvoice))
                {
                    originalInvoice = models.GetTable<InvoiceItem>().First(v => v.InvoiceID == prodItem.InvoiceID);
                    invoiceCache[prodItem.InvoiceID] = originalInvoice;
                }
                if (_allowanceItem.BuyerId != originalInvoice!.InvoiceBuyer?.ReceiptNo)
                {
                    return new Exception(String.Format(MessageResources.InvalidBuyerId, _allowanceItem.BuyerId));
                }

                //折讓日期不可早於原發票日期：早於時調整為發票次日（以日期比較，忽略發票時間部分）
                if (originalInvoice.InvoiceDate.HasValue && _allowanceDate < originalInvoice.InvoiceDate.Value.Date)
                {
                    _allowanceDate = originalInvoice.InvoiceDate.Value.Date.AddDays(1);
                }

                _allowanceItem.TotalAmount += i.Amount;
                _allowanceItem.TaxAmount += i.Tax;

                var allowanceItem = new InvoiceAllowanceItem
                {
                    Amount = i.Amount,
                    InvoiceNo = $"{originalInvoice.TrackCode}{originalInvoice.No}",
                    InvoiceDate = originalInvoice.InvoiceDate,
                    Piece = i.Quantity,
                    PieceUnit = i.Unit,
                    OriginalDescription = i.OriginalDescription,
                    OriginalSequenceNo = prodItem!.No,
                    TaxType = i.TaxType,
                    No = (short)(_productItems.Count + 1),
                    UnitCost = i.UnitPrice,
                    Tax = i.Tax,
                    //原發票品項應寫入 ProductItemID；ItemID 是折讓品項自身的主鍵
                    ProductItemID = prodItem.ItemID,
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
                InvoiceAllowanceBuyer = new InvoiceAllowanceBuyer
                {
                    Name = _allowanceItem.BuyerName,
                    ReceiptNo = _allowanceItem.BuyerId,
                    CustomerID = _allowanceItem.GoogleId,
                    ContactName = _allowanceItem.BuyerName,
                    CustomerName = _allowanceItem.BuyerName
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
