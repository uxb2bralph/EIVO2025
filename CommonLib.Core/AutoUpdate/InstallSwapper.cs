using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CommonLib.Core.AutoUpdate
{
    /// <summary>
    /// 以新版檔案覆蓋安裝目錄，被取代的檔案移到備份目錄；可完整還原。
    /// 不刪除安裝目錄中新版沒有的檔案。
    /// </summary>
    public class InstallSwapper
    {
        /// <summary>執行期資料，任何情況都不可被套件覆蓋。</summary>
        public static readonly string[] ProtectedFolders = ["App_Data", "logs", "_update"];

        private readonly string _source;
        private readonly string _target;
        private readonly string _backup;
        private readonly TimeSpan _retryTimeout;
        private readonly List<string> _applied = [];

        public InstallSwapper(string source, string target, string backup, TimeSpan? retryTimeout = null)
        {
            _source = Path.GetFullPath(source);
            _target = Path.GetFullPath(target);
            _backup = Path.GetFullPath(backup);
            _retryTimeout = retryTimeout ?? TimeSpan.FromSeconds(30);
        }

        /// <summary>覆蓋檔案；中途失敗時先還原已處理的檔案再拋出例外。</summary>
        public void Apply()
        {
            if (Directory.Exists(_backup))
            {
                Directory.Delete(_backup, true);
            }
            Directory.CreateDirectory(_backup);

            var files = Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(_source, f))
                .Where(f => !IsProtected(f))
                .ToList();

            try
            {
                foreach (var file in files)
                {
                    var target = Path.Combine(_target, file);
                    if (File.Exists(target))
                    {
                        Move(target, Path.Combine(_backup, file));
                    }
                    // 先登記再複製：複製到一半失敗時，還原程序才會清掉不完整的檔案
                    _applied.Add(file);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Retry(() => File.Copy(Path.Combine(_source, file), target, true));
                }
            }
            catch
            {
                Rollback();
                throw;
            }
        }

        /// <summary>移除新版檔案並放回備份；可重複呼叫，已還原的檔案不會再處理。</summary>
        public void Rollback()
        {
            for (int i = _applied.Count - 1; i >= 0; i--)
            {
                var target = Path.Combine(_target, _applied[i]);
                var backup = Path.Combine(_backup, _applied[i]);
                if (File.Exists(backup))
                {
                    Move(backup, target);
                }
                else
                {
                    Retry(() => File.Delete(target));
                }
                _applied.RemoveAt(i);
            }
        }

        private static bool IsProtected(string relativePath)
            => ProtectedFolders.Contains(
                relativePath.Split(Path.DirectorySeparatorChar, 2)[0], StringComparer.OrdinalIgnoreCase);

        private void Move(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Retry(() => File.Move(from, to, true));
        }

        /// <summary>程序剛結束或防毒掃描時檔案可能短暫鎖定。</summary>
        private void Retry(Action action)
        {
            var deadline = DateTime.UtcNow + _retryTimeout;
            while (true)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(500);
                }
            }
        }
    }
}
