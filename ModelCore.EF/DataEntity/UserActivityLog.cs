using System;
using System.Collections.Generic;

namespace ModelCore.DataEntity;

/// <summary>
/// 使用者於 Web UI 的操作稽核軌跡（dbo.UserActivityLog）。
/// </summary>
/// <remarks>
/// 只寫不讀的紀錄表，刻意不建導覽屬性（UID / RoleID / CompanyID 於 DB 端有 FK，ON DELETE SET NULL），
/// 避免寫入時牽動 UserProfile 等實體的追蹤與 Lazy Loading。
/// </remarks>
public partial class UserActivityLog
{
    public long LogID { get; set; }

    public Guid CorrelationId { get; set; }

    public DateTime LogTime { get; set; }

    public int? UID { get; set; }

    public string? PID { get; set; }

    public int? RoleID { get; set; }

    public int? CompanyID { get; set; }

    public string? ClientIP { get; set; }

    public string? UserAgent { get; set; }

    public string HttpMethod { get; set; } = null!;

    public string Url { get; set; } = null!;

    public string? Controller { get; set; }

    public string? Action { get; set; }

    public string? FunctionName { get; set; }

    public string Category { get; set; } = null!;

    public string? Parameters { get; set; }

    public string? ResultInfo { get; set; }

    public int? StatusCode { get; set; }

    public bool IsSuccess { get; set; }

    public string? ErrorMessage { get; set; }

    public int? DurationMs { get; set; }
}
