using System;
using System.Collections.Generic;

namespace ModelCore.DataEntity;

/// <summary>
/// 資料異動前後值稽核（dbo.EntityChangeLog），由 <see cref="ModelCore.Auditing.EntityChangeInterceptor"/> 產生。
/// </summary>
/// <remarks>
/// 以 CorrelationId 與同一請求的 <see cref="UserActivityLog"/> 串接。刻意不建導覽屬性。
/// </remarks>
public partial class EntityChangeLog
{
    public long ChangeID { get; set; }

    public Guid? CorrelationId { get; set; }

    public DateTime LogTime { get; set; }

    public int? UID { get; set; }

    public string TableName { get; set; } = null!;

    public string EntityKey { get; set; } = null!;

    /// <summary>I / U / D</summary>
    public string Operation { get; set; } = null!;

    /// <summary>JSON：[{ "Field":"Status","Old":1,"New":3 }]；批次摘要為 { "Count": n }。</summary>
    public string? Changes { get; set; }
}
