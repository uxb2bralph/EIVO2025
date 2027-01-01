using System.Text;
using CommonLib.Core.DataWork;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Locale;
using WebHome.Helper;
using WebHome.Test.Infrastructure;
using static WebHome.Test.Infrastructure.AccountTestData;

namespace WebHome.Test.Helper
{
    public class BranchBusinessCounterpartUploadManagerTests
    {
        /// <summary>店號空白只標示該列錯誤，其他資料列仍須完成檢核。</summary>
        [Fact]
        public void ParseData_ReportsBlankBranchNo_AndKeepsCheckingOtherRows()
        {
            using var db = new TestApplicationDbContext($"BranchImport_{Guid.NewGuid():N}");
            using var manager = new BranchBusinessCounterpartUploadManager(new GenericDbContext<ApplicationDbContext>(db))
            {
                MasterID = 1,
                BusinessType = Naming.InvoiceCenterBusinessType.銷項,
            };

            Parse(manager, """
                空白店號,12345678,a@example.com,地址,02,
                空白店號二,12345678,a@example.com,地址,02,
                正常分店,87654321,b@example.com,地址,02,S001
                """);

            Assert.False(manager.IsValid);
            Assert.Equal(["第1筆:店號錯誤", "第2筆:店號錯誤", null], manager.ItemList.Select(i => i.Status));
            Assert.Equal(Naming.UploadStatusDefinition.等待匯入, manager.ItemList[2].UploadStatus);
            var user = Assert.Single(db.UserProfile.Local);
            Assert.Equal("S001", user.PID);
            // 密碼只能由啟用信設定
            Assert.Null(user.Password2);
            Assert.Null(user.Password);
        }

        /// <summary>店號與既有帳號相同時，只能改派匯入者有權管理或自己專屬的分店帳號。</summary>
        [Theory]
        [InlineData(ManagerA, Admin, false)]
        [InlineData(ManagerA, ManagerB, false)]
        [InlineData(ManagerA, SysInA, false)]
        [InlineData(ManagerA, NoRole, false)]
        [InlineData(null, StaffA, false)]
        [InlineData(ManagerA, StaffA, true)]
        [InlineData(Admin, ManagerB, true)]
        [InlineData(ManagerA, OwnBranch, true)]
        [InlineData(ManagerA, SharedBranch, false)]
        [InlineData(ManagerA, OtherBranch, false)]
        public void ParseData_ReassignsOnlyManagedAccounts(int? importer, int target, bool allowed)
        {
            using var db = new TestApplicationDbContext($"BranchImport_{Guid.NewGuid():N}");
            Seed(db);
            AddBranchUser(db, OwnBranch, 101, CompanyA);
            AddBranchUser(db, SharedBranch, 102, CompanyA, CompanyB);
            AddBranchUser(db, OtherBranch, 103, CompanyB);
            db.SaveChanges();
            db.ChangeTracker.Clear();
            var before = RolesOf(db, target);

            using var manager = new BranchBusinessCounterpartUploadManager(new GenericDbContext<ApplicationDbContext>(db))
            {
                MasterID = CompanyA,
                BusinessType = Naming.InvoiceCenterBusinessType.銷項,
            };
            if (importer.HasValue)
            {
                manager.Importer = new UserProfileWrapper(db.UserProfile.Single(u => u.UID == importer));
                manager.Importer.DetermineUserRole();
            }

            Parse(manager, $"新分店,87654321,b@example.com,地址,02,user{target}");
            db.SaveChanges();

            Assert.Equal(allowed, manager.IsValid);
            Assert.Equal(allowed ? null : "第1筆:店號與其他使用者的帳號相同", manager.ItemList.Single().Status);
            Assert.Equal(allowed ? [(int)Naming.RoleID.分店相對營業人] : before, RolesOf(db, target));
        }

        private const int OwnBranch = 201, SharedBranch = 202, OtherBranch = 203;

        private static int[] RolesOf(ApplicationDbContext db, int uid)
            => db.Set<UserRole>().Where(r => r.UID == uid).Select(r => r.RoleID).ToArray();

        private static void AddBranchUser(ApplicationDbContext db, int uid, int companyId, params int[] masters)
        {
            db.Set<Organization>().Add(new Organization { CompanyID = companyId, ReceiptNo = $"{companyId:00000000}", CompanyName = $"C{companyId}" });
            db.Set<OrganizationCategory>().Add(new OrganizationCategory
            {
                OrgaCateID = companyId, CompanyID = companyId, CategoryID = (int)Naming.CategoryID.COMP_E_INVOICE_B2C_BUYER,
            });
            foreach (var master in masters)
            {
                db.Set<BusinessRelationship>().Add(new BusinessRelationship
                {
                    MasterID = master, RelativeID = companyId, BusinessID = (int)Naming.InvoiceCenterBusinessType.銷項,
                });
            }
            db.UserProfile.Add(new UserProfile { UID = uid, PID = $"user{uid}" });
            db.Set<UserRole>().Add(new UserRole { UID = uid, OrgaCateID = companyId, RoleID = (int)Naming.RoleID.分店相對營業人 });
        }

        private static void Parse(BranchBusinessCounterpartUploadManager manager, string rows)
        {
            var file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, "名稱,統編,電子郵件,地址,電話,店號\n" + rows, Encoding.UTF8);
                manager.ParseData(new UserProfile(), file, Encoding.UTF8);
            }
            finally
            {
                File.Delete(file);
            }
        }
    }
}
