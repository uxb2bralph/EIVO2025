using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet;

namespace CommonLib.Utility
{
    public static class NetTool
    {
        /// <summary>
        /// 以 SFTP 將遠端 <paramref name="remotePath"/> 下所有檔案（含子資料夾）完整下載到本地 <paramref name="localPath"/>。
        /// </summary>
        /// <param name="host">主機，可帶連接埠，如 <c>sftp.example.com:2222</c>；未指定時為 22。</param>
        /// <param name="user">登入帳號。</param>
        /// <param name="password">
        /// keyAuth == false：登入密碼。<br/>
        /// keyAuth == true：私鑰檔路徑；空白則依序使用 %USERPROFILE%\.ssh\id_ed25519 | id_ecdsa | id_rsa。
        /// </param>
        /// <param name="remotePath">遠端目錄；若為單一檔案則僅下載該檔案。</param>
        /// <param name="localPath">本地目的目錄，不存在時自動建立。</param>
        /// <param name="keyAuth">是否使用 public key authentication。</param>
        public static async Task SftpPathDownloadAsync(string host, string user, string password, string remotePath, string localPath, bool keyAuth = false, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(host);
            ArgumentException.ThrowIfNullOrWhiteSpace(user);
            ArgumentException.ThrowIfNullOrWhiteSpace(localPath);

            var (hostName, port) = ParseHost(host);
            var connection = new ConnectionInfo(hostName, port, user, CreateAuthentication(user, password, keyAuth));

            using var sftp = new SftpClient(connection);
            await sftp.ConnectAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var remoteRoot = String.IsNullOrWhiteSpace(remotePath) ? sftp.WorkingDirectory : remotePath;
                var attributes = await sftp.GetAttributesAsync(remoteRoot, cancellationToken).ConfigureAwait(false);

                Directory.CreateDirectory(localPath);
                if (attributes.IsDirectory)
                {
                    await DownloadDirectoryAsync(sftp, remoteRoot, localPath, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    var fileName = remoteRoot.TrimEnd('/').Split('/').Last();
                    await DownloadFileAsync(sftp, remoteRoot, Path.Combine(localPath, fileName), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                if (sftp.IsConnected)
                {
                    sftp.Disconnect();
                }
            }
        }

        private static async Task DownloadDirectoryAsync(SftpClient sftp, string remoteDir, string localDir, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(localDir);

            await foreach (var entry in sftp.ListDirectoryAsync(remoteDir, cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entry.Name == "." || entry.Name == "..")
                {
                    continue;
                }

                var localTarget = Path.Combine(localDir, SanitizeFileName(entry.Name));

                if (entry.IsDirectory)
                {
                    await DownloadDirectoryAsync(sftp, entry.FullName, localTarget, cancellationToken).ConfigureAwait(false);
                }
                else if (entry.IsRegularFile)
                {
                    await DownloadFileAsync(sftp, entry.FullName, localTarget, cancellationToken).ConfigureAwait(false);
                }
                // 符號連結、裝置檔等略過，避免循環連結造成無限遞迴。
            }
        }

        private static async Task DownloadFileAsync(SftpClient sftp, string remoteFile, string localFile, CancellationToken cancellationToken)
        {
            try
            {
                // File.Create 會截斷既有檔案（OpenWrite 不會，覆寫較短內容時會殘留舊尾端）。
                await using var stream = File.Create(localFile);
                await sftp.DownloadFileAsync(remoteFile, stream, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // 下載中斷 / 取消時不留下不完整的檔案。
                try { File.Delete(localFile); } catch { }
                throw;
            }
        }

        private static AuthenticationMethod CreateAuthentication(string user, string password, bool keyAuth)
        {
            if (!keyAuth)
            {
                return new PasswordAuthenticationMethod(user, password ?? String.Empty);
            }

            IEnumerable<string> keyPaths;
            if (!String.IsNullOrWhiteSpace(password))
            {
                if (!File.Exists(password))
                {
                    throw new FileNotFoundException("SFTP 金鑰登入找不到指定的私鑰檔。", password);
                }
                keyPaths = [password];
            }
            else
            {
                var sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
                keyPaths = new[] { "id_ed25519", "id_ecdsa", "id_rsa" }
                    .Select(k => Path.Combine(sshDir, k))
                    .Where(File.Exists)
                    .ToArray();
                if (!keyPaths.Any())
                {
                    throw new FileNotFoundException($"SFTP 金鑰登入找不到私鑰檔：{sshDir}\\id_ed25519|id_ecdsa|id_rsa");
                }
            }

            var keyFiles = keyPaths.Select(k => (IPrivateKeySource)new PrivateKeyFile(k)).ToArray();
            return new PrivateKeyAuthenticationMethod(user, keyFiles);
        }

        private static (string host, int port) ParseHost(string host)
        {
            var idx = host.LastIndexOf(':');
            if (idx > 0 && host.IndexOf(':') == idx && int.TryParse(host[(idx + 1)..], out var port))
            {
                return (host[..idx], port);
            }
            return (host, 22);
        }

        /// <summary>遠端檔名可能含 Windows 不允許的字元（如 : * ?），替換為底線。</summary>
        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            if (name.IndexOfAny(invalid) < 0)
            {
                return name;
            }
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return sb.ToString();
        }
    }
}
