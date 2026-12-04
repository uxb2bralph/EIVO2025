using System;

namespace WebHome.Infrastructure.Auditing
{
    /// <summary>
    /// 稽核分類（寫入 UserActivityLog.Category）。
    /// </summary>
    public static class AuditCategory
    {
        public const string Create = "Create";
        public const string Update = "Update";
        public const string Delete = "Delete";
        public const string Import = "Import";
        public const string Notify = "Notify";
        public const string Operation = "Operation";

        public const string Login = "Login";
        public const string LoginFailed = "LoginFailed";
        public const string AutoLogin = "AutoLogin";
        public const string Logout = "Logout";
    }

    /// <summary>
    /// 標示此 Action 須寫入稽核軌跡，並提供業務功能名稱。
    /// </summary>
    /// <remarks>
    /// 未標示的 Action 由 <see cref="AuditClassifier"/> 依名稱判斷是否屬於異動操作；
    /// 名稱判斷不到、但確實會異動資料的 Action（或想顯示中文功能名稱者）再補上此標註。
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class AuditActionAttribute : Attribute
    {
        public AuditActionAttribute(string functionName)
        {
            FunctionName = functionName;
        }

        /// <summary>業務功能名稱，例如「線上作廢發票」。</summary>
        public string FunctionName { get; }

        /// <summary>稽核分類，見 <see cref="AuditCategory"/>；未指定時依 Action 名稱判斷。</summary>
        public string? Category { get; set; }
    }

    /// <summary>
    /// 排除稽核：用於系統對系統的 API 控制器，或名稱看似異動、實際上不需稽核的 Action。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class NoAuditAttribute : Attribute
    {
    }
}
