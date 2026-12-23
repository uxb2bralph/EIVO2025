using CommonLib.Utility;
using CommonLib.Utility.Properties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ProcessorUnit.Properties
{
    public partial class AppSettings : AppSettingsBase
    {
        static AppSettings()
        {
            _default = Initialize<AppSettings>(typeof(AppSettings).Namespace);
        }

        public AppSettings() : base()
        {

        }

        static AppSettings _default;
        public static AppSettings Default => _default;

        public static void Reload()
        {
            Reload<AppSettings>(ref _default, typeof(AppSettings).Namespace);
        }

        public Guid InstanceID { get; set; } = Guid.NewGuid();
        public int ProcessorID { get; set; }
        public String? ResponsePath { get; set; }
        public String? PersistenceModelPath { get; set; } = "Persistence";
        public String? EIVOPortal { get; set; } = "http://localhost:2598";

        /// <summary>自 EIVOPortal 檢查並自動換版。由服務管理程式（NSSM 等）代管重啟時須停用。</summary>
        public bool AutoUpdateEnabled { get; set; } = true;
        public double AutoUpdateIntervalMinutes { get; set; } = 10;
        /// <summary>允許以非加密 HTTP 向其他主機下載更新；套件會被直接執行，僅限可信任的內部網路。</summary>
        public bool AutoUpdateAllowHttp { get; set; } = false;
    }
}
