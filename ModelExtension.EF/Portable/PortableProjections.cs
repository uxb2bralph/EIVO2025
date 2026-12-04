using System.Linq.Expressions;
using ModelCore.DataEntity;
using ModelCore.DTOs.Portable;

namespace ModelCore.Portable
{
    /// <summary>
    /// 匯出投影：在 IQueryable 上直接 Select 成 DTO，由 EF Core 翻譯成 SQL，
    /// 不經 Include / Lazy Loading，避免 N+1 與 Proxy 序列化問題。
    /// 注意：此處只能使用 EF Core 可翻譯的運算，不可呼叫自訂擴充方法。
    /// </summary>
    public static class PortableProjections
    {
        public static readonly Expression<Func<InvoiceItem, InvoicePortableDto>> Invoice = i => new InvoicePortableDto
        {
            SourceInvoiceID = i.InvoiceID,
            TrackCode = i.TrackCode,
            No = i.No,
            InvoiceDate = i.InvoiceDate,
            CheckNo = i.CheckNo,
            Remark = i.Remark,
            BuyerRemark = i.BuyerRemark,
            CustomsClearanceMark = i.CustomsClearanceMark,
            TaxCenter = i.TaxCenter,
            PermitDate = i.PermitDate,
            PermitWord = i.PermitWord,
            PermitNumber = i.PermitNumber,
            Category = i.Category,
            RelateNumber = i.RelateNumber,
            InvoiceType = i.InvoiceType,
            GroupMark = i.GroupMark,
            DonateMark = i.DonateMark,
            RandomNo = i.RandomNo,
            BondedAreaConfirm = i.BondedAreaConfirm,
            PrintMark = i.PrintMark,
            ProcessType = i.ProcessType,
            Revoked = i.Revoked,

            Seller = i.Seller == null ? null : new PortableOrganizationRef
            {
                ReceiptNo = i.Seller.ReceiptNo ?? "",
                CompanyName = i.Seller.CompanyName,
                Addr = i.Seller.Addr,
                Phone = i.Seller.Phone,
                ContactEmail = i.Seller.ContactEmail,
            },
            Donation = i.Donation == null ? null : new PortableOrganizationRef
            {
                ReceiptNo = i.Donation.ReceiptNo ?? "",
                CompanyName = i.Donation.CompanyName,
                Addr = i.Donation.Addr,
                Phone = i.Donation.Phone,
                ContactEmail = i.Donation.ContactEmail,
            },
            Track = i.Track == null ? null : new PortableTrackRef
            {
                TrackCode = i.Track.TrackCode,
                Year = i.Track.Year,
                PeriodNo = i.Track.PeriodNo,
                InvoiceType = i.Track.InvoiceType,
            },

            Document = new PortableDocumentDto
            {
                DocType = i.CDS_Document.DocType,
                DocDate = i.CDS_Document.DocDate,
                ProcessType = i.CDS_Document.ProcessType,
                OwnerReceiptNo = i.CDS_Document.DocumentOwner == null ? null : i.CDS_Document.DocumentOwner.Owner.ReceiptNo,
                OwnerClientID = i.CDS_Document.DocumentOwner == null ? null : i.CDS_Document.DocumentOwner.ClientID,
            },

            InvoiceSeller = i.InvoiceSeller == null ? null : new PortablePartyDto
            {
                ReceiptNo = i.InvoiceSeller.ReceiptNo,
                Name = i.InvoiceSeller.Name,
                CustomerName = i.InvoiceSeller.CustomerName,
                PostCode = i.InvoiceSeller.PostCode,
                Address = i.InvoiceSeller.Address,
                CustomerID = i.InvoiceSeller.CustomerID,
                ContactName = i.InvoiceSeller.ContactName,
                Phone = i.InvoiceSeller.Phone,
                EMail = i.InvoiceSeller.EMail,
                Fax = i.InvoiceSeller.Fax,
                PersonInCharge = i.InvoiceSeller.PersonInCharge,
                RoleRemark = i.InvoiceSeller.RoleRemark,
                Organization = i.InvoiceSeller.Seller == null ? null : new PortableOrganizationRef
                {
                    ReceiptNo = i.InvoiceSeller.Seller.ReceiptNo ?? "",
                    CompanyName = i.InvoiceSeller.Seller.CompanyName,
                    Addr = i.InvoiceSeller.Seller.Addr,
                    Phone = i.InvoiceSeller.Seller.Phone,
                    ContactEmail = i.InvoiceSeller.Seller.ContactEmail,
                },
            },
            InvoiceBuyer = i.InvoiceBuyer == null ? null : new PortablePartyDto
            {
                ReceiptNo = i.InvoiceBuyer.ReceiptNo,
                Name = i.InvoiceBuyer.Name,
                CustomerName = i.InvoiceBuyer.CustomerName,
                PostCode = i.InvoiceBuyer.PostCode,
                Address = i.InvoiceBuyer.Address,
                CustomerID = i.InvoiceBuyer.CustomerID,
                ContactName = i.InvoiceBuyer.ContactName,
                Phone = i.InvoiceBuyer.Phone,
                EMail = i.InvoiceBuyer.EMail,
                Fax = i.InvoiceBuyer.Fax,
                PersonInCharge = i.InvoiceBuyer.PersonInCharge,
                RoleRemark = i.InvoiceBuyer.RoleRemark,
                CustomerNumber = i.InvoiceBuyer.CustomerNumber,
                BuyerMark = i.InvoiceBuyer.BuyerMark,
                Organization = i.InvoiceBuyer.Buyer == null ? null : new PortableOrganizationRef
                {
                    ReceiptNo = i.InvoiceBuyer.Buyer.ReceiptNo ?? "",
                    CompanyName = i.InvoiceBuyer.Buyer.CompanyName,
                    Addr = i.InvoiceBuyer.Buyer.Addr,
                    Phone = i.InvoiceBuyer.Buyer.Phone,
                    ContactEmail = i.InvoiceBuyer.Buyer.ContactEmail,
                },
            },
            Amount = i.InvoiceAmountType == null ? null : new InvoiceAmountPortableDto
            {
                TaxType = i.InvoiceAmountType.TaxType,
                SalesAmount = i.InvoiceAmountType.SalesAmount,
                TaxAmount = i.InvoiceAmountType.TaxAmount,
                TaxRate = i.InvoiceAmountType.TaxRate,
                TotalAmount = i.InvoiceAmountType.TotalAmount,
                TotalAmountInChinese = i.InvoiceAmountType.TotalAmountInChinese,
                DiscountAmount = i.InvoiceAmountType.DiscountAmount,
                Adjustment = i.InvoiceAmountType.Adjustment,
                OriginalCurrencyAmount = i.InvoiceAmountType.OriginalCurrencyAmount,
                ExchangeRate = i.InvoiceAmountType.ExchangeRate,
                FreeTaxSalesAmount = i.InvoiceAmountType.FreeTaxSalesAmount,
                ZeroTaxSalesAmount = i.InvoiceAmountType.ZeroTaxSalesAmount,
                BondedAreaConfirm = i.InvoiceAmountType.BondedAreaConfirm,
                ZeroTaxRateReason = i.InvoiceAmountType.ZeroTaxRateReason,
                Currency = i.InvoiceAmountType.Currency == null ? null : new PortableCurrencyRef
                {
                    CurrencyID = i.InvoiceAmountType.Currency.CurrencyID,
                    AbbrevName = i.InvoiceAmountType.Currency.AbbrevName,
                    CurrencyName = i.InvoiceAmountType.Currency.CurrencyName,
                    FormatPattern = i.InvoiceAmountType.Currency.FormatPattern,
                    Decimals = i.InvoiceAmountType.Currency.Decimals,
                },
            },
            Carrier = i.InvoiceCarrier == null ? null : new InvoiceCarrierPortableDto
            {
                CarrierType = i.InvoiceCarrier.CarrierType,
                CarrierNo = i.InvoiceCarrier.CarrierNo,
                CarrierNo2 = i.InvoiceCarrier.CarrierNo2,
            },
            InvoiceDonation = i.InvoiceDonation == null ? null : new InvoiceDonationPortableDto
            {
                AgencyCode = i.InvoiceDonation.AgencyCode,
            },
            Extension = i.InvoiceItemExtension == null ? null : new InvoiceExtensionPortableDto
            {
                ExtraRemark = i.InvoiceItemExtension.ExtraRemark,
                ProjectNo = i.InvoiceItemExtension.ProjectNo,
                PurchaseNo = i.InvoiceItemExtension.PurchaseNo,
                StampDutyFlag = i.InvoiceItemExtension.StampDutyFlag,
            },
            PurchaseOrder = i.InvoicePurchaseOrder == null ? null : new InvoicePurchaseOrderPortableDto
            {
                OrderNo = i.InvoicePurchaseOrder.OrderNo,
                PurchaseDate = i.InvoicePurchaseOrder.PurchaseDate,
                Seller = i.InvoicePurchaseOrder.Seller == null ? null : new PortableOrganizationRef
                {
                    ReceiptNo = i.InvoicePurchaseOrder.Seller.ReceiptNo ?? "",
                    CompanyName = i.InvoicePurchaseOrder.Seller.CompanyName,
                    Addr = i.InvoicePurchaseOrder.Seller.Addr,
                    Phone = i.InvoicePurchaseOrder.Seller.Phone,
                    ContactEmail = i.InvoicePurchaseOrder.Seller.ContactEmail,
                },
            },
            Cancellation = i.InvoiceCancellation == null ? null : new InvoiceCancellationPortableDto
            {
                CancellationNo = i.InvoiceCancellation.CancellationNo,
                CancelDate = i.InvoiceCancellation.CancelDate,
                CancelReason = i.InvoiceCancellation.CancelReason,
                ReturnTaxDocumentNo = i.InvoiceCancellation.ReturnTaxDocumentNo,
                Remark = i.InvoiceCancellation.Remark,
            },
            Products = i.Product
                .OrderBy(p => p.ProductID)
                .Select(p => new InvoiceProductPortableDto
                {
                    Brief = p.Brief,
                    Items = p.InvoiceProductItem
                        .OrderBy(t => t.No).ThenBy(t => t.ItemID)
                        .Select(t => new InvoiceProductItemPortableDto
                        {
                            No = t.No,
                            Spec = t.Spec,
                            Piece = t.Piece,
                            Piece2 = t.Piece2,
                            PieceUnit = t.PieceUnit,
                            PieceUnit2 = t.PieceUnit2,
                            Weight = t.Weight,
                            WeightUnit = t.WeightUnit,
                            UnitFreight = t.UnitFreight,
                            UnitCost = t.UnitCost,
                            UnitCost2 = t.UnitCost2,
                            FreightAmount = t.FreightAmount,
                            CostAmount = t.CostAmount,
                            CostAmount2 = t.CostAmount2,
                            OriginalPrice = t.OriginalPrice,
                            Remark = t.Remark,
                            RelateNumber = t.RelateNumber,
                            TaxType = t.TaxType,
                            ItemNo = t.ItemNo,
                        }).ToList(),
                }).ToList(),
        };

        public static readonly Expression<Func<InvoiceAllowance, AllowancePortableDto>> Allowance = a => new AllowancePortableDto
        {
            SourceAllowanceID = a.AllowanceID,
            AllowanceNumber = a.AllowanceNumber,
            AllowanceType = a.AllowanceType,
            AllowanceDate = a.AllowanceDate,
            TotalAmount = a.TotalAmount,
            TaxAmount = a.TaxAmount,
            SellerId = a.SellerId,
            BuyerId = a.BuyerId,
            IssueDate = a.IssueDate,

            Invoice = a.Invoice == null ? null : new PortableInvoiceRef
            {
                TrackCode = a.Invoice.TrackCode,
                No = a.Invoice.No,
                InvoiceDate = a.Invoice.InvoiceDate,
                SellerReceiptNo = a.Invoice.Seller == null ? null : a.Invoice.Seller.ReceiptNo,
            },
            Currency = a.Currency == null ? null : new PortableCurrencyRef
            {
                CurrencyID = a.Currency.CurrencyID,
                AbbrevName = a.Currency.AbbrevName,
                CurrencyName = a.Currency.CurrencyName,
                FormatPattern = a.Currency.FormatPattern,
                Decimals = a.Currency.Decimals,
            },

            Document = new PortableDocumentDto
            {
                DocType = a.CDS_Document.DocType,
                DocDate = a.CDS_Document.DocDate,
                ProcessType = a.CDS_Document.ProcessType,
                OwnerReceiptNo = a.CDS_Document.DocumentOwner == null ? null : a.CDS_Document.DocumentOwner.Owner.ReceiptNo,
                OwnerClientID = a.CDS_Document.DocumentOwner == null ? null : a.CDS_Document.DocumentOwner.ClientID,
            },
            AllowanceSeller = a.InvoiceAllowanceSeller == null ? null : new PortablePartyDto
            {
                ReceiptNo = a.InvoiceAllowanceSeller.ReceiptNo,
                Name = a.InvoiceAllowanceSeller.Name,
                CustomerName = a.InvoiceAllowanceSeller.CustomerName,
                PostCode = a.InvoiceAllowanceSeller.PostCode,
                Address = a.InvoiceAllowanceSeller.Address,
                CustomerID = a.InvoiceAllowanceSeller.CustomerID,
                ContactName = a.InvoiceAllowanceSeller.ContactName,
                Phone = a.InvoiceAllowanceSeller.Phone,
                EMail = a.InvoiceAllowanceSeller.EMail,
                Fax = a.InvoiceAllowanceSeller.Fax,
                PersonInCharge = a.InvoiceAllowanceSeller.PersonInCharge,
                RoleRemark = a.InvoiceAllowanceSeller.RoleRemark,
                Organization = a.InvoiceAllowanceSeller.Seller == null ? null : new PortableOrganizationRef
                {
                    ReceiptNo = a.InvoiceAllowanceSeller.Seller.ReceiptNo ?? "",
                    CompanyName = a.InvoiceAllowanceSeller.Seller.CompanyName,
                    Addr = a.InvoiceAllowanceSeller.Seller.Addr,
                    Phone = a.InvoiceAllowanceSeller.Seller.Phone,
                    ContactEmail = a.InvoiceAllowanceSeller.Seller.ContactEmail,
                },
            },
            AllowanceBuyer = a.InvoiceAllowanceBuyer == null ? null : new PortablePartyDto
            {
                ReceiptNo = a.InvoiceAllowanceBuyer.ReceiptNo,
                Name = a.InvoiceAllowanceBuyer.Name,
                CustomerName = a.InvoiceAllowanceBuyer.CustomerName,
                PostCode = a.InvoiceAllowanceBuyer.PostCode,
                Address = a.InvoiceAllowanceBuyer.Address,
                CustomerID = a.InvoiceAllowanceBuyer.CustomerID,
                ContactName = a.InvoiceAllowanceBuyer.ContactName,
                Phone = a.InvoiceAllowanceBuyer.Phone,
                EMail = a.InvoiceAllowanceBuyer.EMail,
                Fax = a.InvoiceAllowanceBuyer.Fax,
                PersonInCharge = a.InvoiceAllowanceBuyer.PersonInCharge,
                RoleRemark = a.InvoiceAllowanceBuyer.RoleRemark,
                Organization = a.InvoiceAllowanceBuyer.Buyer == null ? null : new PortableOrganizationRef
                {
                    ReceiptNo = a.InvoiceAllowanceBuyer.Buyer.ReceiptNo ?? "",
                    CompanyName = a.InvoiceAllowanceBuyer.Buyer.CompanyName,
                    Addr = a.InvoiceAllowanceBuyer.Buyer.Addr,
                    Phone = a.InvoiceAllowanceBuyer.Buyer.Phone,
                    ContactEmail = a.InvoiceAllowanceBuyer.Buyer.ContactEmail,
                },
            },
            ExtraRemark = a.InvoiceAllowanceItemExtension == null ? null : a.InvoiceAllowanceItemExtension.ExtraRemark,
            Cancellation = a.InvoiceAllowanceCancellation == null ? null : new AllowanceCancellationPortableDto
            {
                CancelDate = a.InvoiceAllowanceCancellation.CancelDate,
                CancelReason = a.InvoiceAllowanceCancellation.CancelReason,
                Remark = a.InvoiceAllowanceCancellation.Remark,
            },
            Items = a.InvoiceAllowanceDetails
                .OrderBy(t => t.No).ThenBy(t => t.ItemID)
                .Select(t => new AllowanceItemPortableDto
                {
                    No = t.No,
                    InvoiceNo = t.InvoiceNo,
                    InvoiceDate = t.InvoiceDate,
                    Piece = t.Piece,
                    Piece2 = t.Piece2,
                    PieceUnit = t.PieceUnit,
                    PieceUnit2 = t.PieceUnit2,
                    Amount = t.Amount,
                    Amount2 = t.Amount2,
                    Tax = t.Tax,
                    UnitCost = t.UnitCost,
                    UnitCost2 = t.UnitCost2,
                    ItemNo = t.ItemNo,
                    OriginalSequenceNo = t.OriginalSequenceNo,
                    OriginalDescription = t.OriginalDescription,
                    TaxType = t.TaxType,
                    Remark = t.Remark,
                    ProductItemNo = t.ProductItem == null ? null : t.ProductItem.No,
                    ProductItemInvoice = t.ProductItem == null || t.ProductItem.Product == null ? null
                        : t.ProductItem.Product.Invoice
                            .Select(v => new PortableInvoiceRef
                            {
                                TrackCode = v.TrackCode,
                                No = v.No,
                                InvoiceDate = v.InvoiceDate,
                                SellerReceiptNo = v.Seller == null ? null : v.Seller.ReceiptNo,
                            }).FirstOrDefault(),
                }).ToList(),
        };
    }
}
