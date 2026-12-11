using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;

namespace ModelCore.Models.ViewModel
{
    public class POSDeviceViewModel : AuthTokenViewModel
    {
        [JsonIgnore]
        public String company_id
        {
            get => SellerID;
            set => SellerID = value;
        }

        public int? quantity { get; set; }

        public int? Booklet { get; set; }
        public String? InvoiceNo { get; set; }
        public String? AllowanceNo { get; set; }
        public DateTime? InvoiceDate { get; set; }
        public String? DeviceNo { get; set; }
        /// <summary>
        /// 上一批已成功落地的加密鍵值（GetPrintableInvoiceKey 確認用），伺服器據此移除其待列印佇列。
        /// </summary>
        public String[]? LastReceivedKey { get; set; }
    }
}