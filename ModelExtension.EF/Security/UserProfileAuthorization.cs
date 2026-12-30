using CommonLib.Core.DataWork;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Helper;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using System.Linq;

namespace ModelCore.Security
{
    /// <summary>使用者帳號維護（新增／修改）的授權規則。</summary>
    public static class UserProfileAuthorization
    {
        /// <summary>
        /// 檢查 <paramref name="profile"/> 可否提交 <paramref name="viewModel"/>；
        /// 呼叫前須先將 KeyID 解密至 UID。KeyID 只是識別碼，不代表已獲授權。
        /// </summary>
        /// <remarks>
        /// 系統管理員不受限；營業人（ROLE_SELLER）限管理範圍內的帳號與營業人；
        /// 其他使用者只能修改自己的基本資料，不可變更角色或所屬營業人。
        /// </remarks>
        public static bool CanCommitUserProfile(this UserProfileWrapper? profile,
            GenericDbContext<ApplicationDbContext> models, UserProfileViewModel viewModel)
        {
            if (profile == null)
            {
                return false;
            }

            // 指定的帳號不存在時不可退化成新增
            if (viewModel.UID.HasValue
                && !models.GetTable<UserProfile>().Any(u => u.UID == viewModel.UID))
            {
                return false;
            }

            if (profile.IsSystemAdmin())
            {
                return true;
            }

            if (!profile.CanEditUser(models, viewModel.UID))
            {
                return false;
            }

            // 與 CommitUserProfileViewModel 寫入 UserRole 的條件一致
            bool assignsRole = !(viewModel.WaitForCheck == true || viewModel.EditMySelf == true);
            if (!assignsRole)
            {
                return true;
            }

            // SellerID 未填者交由既有欄位驗證回報
            return profile.IsAuthorized(Naming.RoleID.ROLE_SELLER)
                && (!viewModel.SellerID.HasValue
                    || profile.InitializeOrganizationQuery(models).Any(o => o.CompanyID == viewModel.SellerID));
        }

        /// <summary>可否開啟帳號編輯資料：自己、管理範圍內的帳號，或（<paramref name="uid"/> 為 null）新增帳號。</summary>
        public static bool CanEditUser(this UserProfileWrapper? profile,
            GenericDbContext<ApplicationDbContext> models, int? uid)
        {
            if (profile == null)
            {
                return false;
            }

            return uid.HasValue
                ? uid == profile.Entity.UID || profile.CanManageUser(models, uid.Value)
                : profile.IsAuthorized(Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER);
        }

        /// <summary>可否查詢指定營業人的帳號：系統管理員不受限；營業人限自己公司或管理範圍內的營業人。</summary>
        public static bool CanQueryUsersOf(this UserProfileWrapper? profile,
            GenericDbContext<ApplicationDbContext> models, int companyId)
        {
            if (profile.IsSystemAdmin())
            {
                return true;
            }

            return profile != null
                && profile.IsAuthorized(Naming.RoleID.ROLE_SELLER)
                && (profile.CurrentUserRole!.OrganizationCategory.CompanyID == companyId
                    || profile.InitializeOrganizationQuery(models).Any(o => o.CompanyID == companyId));
        }

        /// <summary>可否管理（檢視、啟停用、刪除、重送確認信）指定帳號。</summary>
        public static bool CanManageUser(this UserProfileWrapper? profile,
            GenericDbContext<ApplicationDbContext> models, int uid)
            => profile != null
                && CanManageUser(models, profile.CurrentUserRole?.RoleID, profile.InitializeOrganizationQuery(models), uid);

        /// <summary>
        /// 帳號管理的共用規則（WebHome 與 TaskCenter 皆用）：系統管理員不受限；
        /// 營業人（ROLE_SELLER）限目標帳號的所有角色都在 <paramref name="scope"/> 內，
        /// 避免取得同時屬於其他營業人的帳號，且不可管理系統管理員。
        /// </summary>
        public static bool CanManageUser(GenericDbContext<ApplicationDbContext> models,
            int? operatorRoleId, IQueryable<Organization> scope, int uid)
        {
            if (operatorRoleId == (int)Naming.RoleID.ROLE_SYS)
            {
                return true;
            }

            if (operatorRoleId != (int)Naming.RoleID.ROLE_SELLER)
            {
                return false;
            }

            var roles = models.GetTable<UserRole>().Where(r => r.UID == uid)
                .Select(r => new { r.RoleID, r.OrganizationCategory.CompanyID })
                .ToList();

            if (roles.Count == 0 || roles.Any(r => r.RoleID == (int)Naming.RoleID.ROLE_SYS))
            {
                return false;
            }

            var companies = roles.Select(r => r.CompanyID).Distinct().ToList();
            return scope.Count(o => companies.Contains(o.CompanyID)) == companies.Count;
        }
    }
}
