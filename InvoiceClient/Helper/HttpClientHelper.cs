using CommonLib.Core.Utility;
using InvoiceClient.Properties;
using System.Security.Authentication;

namespace InvoiceClient.Helper
{
    /// <summary>
    /// 統一建立對外連線用的 <see cref="HttpClientHandler"/>，
    /// 讓 TLS 與憑證驗證設定集中在同一處。
    /// </summary>
    public static class HttpClientHelper
    {
        /// <summary>
        /// 建立 HttpClientHandler。
        /// <para>
        /// TLS 版本一律交由作業系統協商(<see cref="SslProtocols.None"/>)。
        /// 若硬帶 Tls13，在 Schannel 不支援 TLS 1.3 的系統(Windows Server 2019、Win10 1909 以前)
        /// 交握會直接失敗於 SEC_E_ALGORITHM_MISMATCH (0x80090331)，不會退讓到 TLS 1.2。
        /// </para>
        /// <para>
        /// 當 <c>AppSettings.TrustAllServerCertificates</c> 為 true 時，略過伺服器憑證驗證；
        /// 僅供內部 CA／自簽憑證或測試環境使用。
        /// </para>
        /// </summary>
        public static HttpClientHandler CreateHandler()
        {
            HttpClientHandler handler = new HttpClientHandler
            {
                SslProtocols = SslProtocols.None,
            };

            if (Settings.Default.TrustAllServerCertificates)
            {
                handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
                Logger.Warn("TrustAllServerCertificates = true：已停用伺服器憑證驗證，請勿用於正式環境。");
            }

            return handler;
        }
    }
}
