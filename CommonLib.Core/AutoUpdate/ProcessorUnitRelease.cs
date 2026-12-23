using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace CommonLib.Core.AutoUpdate
{
    /// <summary>
    /// ProcessorUnit 發佈資訊（manifest.json），由 publish-release.ps1 產生、WebHome 提供、ProcessorUnit 讀取。
    /// </summary>
    public class ProcessorUnitRelease
    {
        public const string ManifestFileName = "manifest.json";

        /// <summary>以 ProcessorUnit 的 InstanceID（proc.ProcessorUnit.ProcessorToken）識別呼叫端。</summary>
        public const string TokenHeader = "X-ProcessorUnit-Token";

        private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

        public string? Version { get; set; }
        public string? FileName { get; set; }
        public string? Sha256 { get; set; }
        public long Size { get; set; }
        public DateTimeOffset? PublishedAt { get; set; }

        public static ProcessorUnitRelease? Parse(string json)
            => JsonSerializer.Deserialize<ProcessorUnitRelease>(json, _jsonOptions);

        /// <summary>讀取發佈目錄；尚未發佈任何版本時回傳 null。</summary>
        public static ProcessorUnitRelease? Load(string releasePath)
        {
            var file = Path.Combine(releasePath, ManifestFileName);
            return File.Exists(file) ? Parse(File.ReadAllText(file)) : null;
        }

        /// <summary>
        /// csproj 未指定版本時組件版本為 1.0.0.0，視為開發建置，不參與自動更新。
        /// </summary>
        public static bool IsStamped(Version? version) => version != null && version > new Version(1, 0, 0, 0);

        public bool IsNewerThan(Version current)
            => System.Version.TryParse(Version, out var version) && version > current;

        /// <summary>檢查套件大小與 SHA-256 是否與發佈資訊相符。</summary>
        public bool Matches(string packageFile)
        {
            using var stream = File.OpenRead(packageFile);
            return stream.Length == Size
                && string.Equals(Convert.ToHexString(SHA256.HashData(stream)), Sha256, StringComparison.OrdinalIgnoreCase);
        }
    }
}
