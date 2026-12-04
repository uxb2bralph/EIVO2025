using System.IO.Compression;
using System.Text;

namespace ModelCore.Portable
{
    /// <summary>
    /// 可攜式資料檔的檔案層處理：接受 .gz / .gzip（壓縮）或 .ndjson（未壓縮），
    /// 匯入前解壓為可 Seek 的暫存檔（匯入須先完整驗證雜湊再回頭讀取），並輸出匯入結果報表。
    /// </summary>
    public static class PortableFile
    {
        public static readonly string[] AcceptedExtensions = [".gz", ".gzip", ".ndjson"];

        public static bool IsAcceptedFileName(string? fileName)
            => !string.IsNullOrEmpty(fileName)
               && AcceptedExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

        /// <summary>以檔頭 magic bytes（1F 8B）判斷是否為 gzip，不依賴副檔名。</summary>
        public static bool IsGZip(string path)
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[2];
            return fs.Read(head) == 2 && head[0] == 0x1F && head[1] == 0x8B;
        }

        public static Task<PortableImportResult> ImportInvoicesFromFileAsync(IPortableDataService service, string path,
            PortableImportOptions? options = null, CancellationToken ct = default)
            => ImportFromFileAsync(path, fs => service.ImportInvoicesAsync(fs, options, ct), ct);

        public static Task<PortableImportResult> ImportAllowancesFromFileAsync(IPortableDataService service, string path,
            PortableImportOptions? options = null, CancellationToken ct = default)
            => ImportFromFileAsync(path, fs => service.ImportAllowancesAsync(fs, options, ct), ct);

        private static async Task<PortableImportResult> ImportFromFileAsync(string path, Func<Stream, Task<PortableImportResult>> import, CancellationToken ct)
        {
            string? tmp = null;
            try
            {
                string source = path;
                if (IsGZip(path))
                {
                    tmp = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid()}.ndjson");
                    await using (var input = File.OpenRead(path))
                    await using (var gzip = new GZipStream(input, CompressionMode.Decompress))
                    await using (var output = File.Create(tmp))
                    {
                        await gzip.CopyToAsync(output, ct);
                    }
                    source = tmp;
                }

                await using var fs = File.OpenRead(source);
                return await import(fs);
            }
            finally
            {
                if (tmp != null)
                {
                    try { File.Delete(tmp); } catch { /* 暫存檔刪除失敗不影響結果 */ }
                }
            }
        }

        /// <summary>輸出匯入結果（CSV，UTF-8 with BOM 供 Excel 直接開啟）。</summary>
        public static async Task WriteResultCsvAsync(PortableImportResult result, string path, CancellationToken ct = default)
        {
            await using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
            await writer.WriteLineAsync($"# 成功 {result.ImportedCount}，略過 {result.SkippedCount}，失敗 {result.FailedCount}");
            if (result.CreatedOrganizations.Count > 0)
                await writer.WriteLineAsync($"# 自動建立營業人（註記停用，請審核）：{string.Join(" ", result.CreatedOrganizations)}");
            if (result.CreatedTrackCodes.Count > 0)
                await writer.WriteLineAsync($"# 自動建立字軌：{string.Join(" ", result.CreatedTrackCodes)}");
            if (result.CreatedCurrencies.Count > 0)
                await writer.WriteLineAsync($"# 自動建立幣別：{string.Join(" ", result.CreatedCurrencies)}");

            await writer.WriteLineAsync("來源ID,號碼,狀態,目的端ID,說明");
            foreach (var e in result.Entries)
            {
                ct.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(string.Join(",",
                    e.SourceID, Csv(e.Key), StatusText(e.Status), e.TargetID?.ToString() ?? "", Csv(e.Message)));
            }
        }

        private static string StatusText(PortableImportStatus status) => status switch
        {
            PortableImportStatus.Imported => "成功",
            PortableImportStatus.Skipped => "略過",
            _ => "失敗",
        };

        private static string Csv(string? value)
            => string.IsNullOrEmpty(value) ? ""
               : value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
