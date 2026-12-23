using CommonLib.Core.AutoUpdate;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ModelCore.DataEntity;
using WebHome.Infrastructure.Auditing;
using WebHome.Properties;

namespace WebHome.Controllers
{
    /// <summary>
    /// 提供 ProcessorUnit 自動更新所需的版本資訊與套件。
    /// 套件放在 App_Data（非 wwwroot），僅已註冊的 ProcessorUnit（proc.ProcessorUnit）可下載。
    /// </summary>
    [Route("ProcessorUnitRelease")]
    [AllowAnonymous]
    [NoAudit]
    public class ProcessorUnitReleaseController : SampleController<InvoiceItem>
    {
        public ProcessorUnitReleaseController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        private static string ReleasePath
            => Path.GetFullPath(Path.Combine(AppSettings.AppRoot, AppSettings.Default.ProcessorUnitReleasePath));

        [HttpGet("Manifest")]
        public IActionResult Manifest()
        {
            if (!IsRegisteredUnit())
            {
                return Unauthorized();
            }

            var release = ProcessorUnitRelease.Load(ReleasePath);
            return release == null ? NotFound() : Json(release);
        }

        [HttpGet("Download")]
        public IActionResult Download([FromQuery] string? version)
        {
            if (!IsRegisteredUnit())
            {
                return Unauthorized();
            }

            var release = ProcessorUnitRelease.Load(ReleasePath);
            if (release?.FileName == null || release.Version != version)
            {
                return NotFound();
            }

            // manifest 只能指向發佈目錄內的檔案
            var file = Path.Combine(ReleasePath, Path.GetFileName(release.FileName));
            return System.IO.File.Exists(file)
                ? PhysicalFile(file, "application/zip", Path.GetFileName(file))
                : NotFound();
        }

        // 回應 401 而非 Unauthorized 導向登入頁，呼叫端才能辨識
        private bool IsRegisteredUnit()
            => Guid.TryParse(Request.Headers[ProcessorUnitRelease.TokenHeader], out var token)
                && models!.GetTable<ProcessorUnit>().Any(p => p.ProcessorToken == token);
    }
}
