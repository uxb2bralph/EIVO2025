using ModelCore.DataEntity;
using ModelCore.Locale;

namespace WebHome.Test.Infrastructure
{
    /// <summary>帳號授權測試資料：營業人 A、B 互不相關；代理 G 代理 A。TaskCenter.Test 亦連結使用。</summary>
    public static class AccountTestData
    {
        public const int CompanySys = 1, CompanyA = 2, CompanyB = 3, CompanyG = 4;

        public const int Admin = 1, ManagerA = 11, StaffA = 12, ManagerB = 21, AgentG = 31,
            SharedAB = 41, NoRole = 42, SysInA = 43, Missing = 999;

        public static void Seed(ApplicationDbContext db)
        {
            AddCompany(db, CompanySys, Naming.CategoryID.COMP_SYS);
            AddCompany(db, CompanyA, Naming.CategoryID.COMP_E_INVOICE_B2C_SELLER);
            AddCompany(db, CompanyB, Naming.CategoryID.COMP_E_INVOICE_B2C_SELLER);
            AddCompany(db, CompanyG, Naming.CategoryID.COMP_INVOICE_AGENT);
            db.Set<InvoiceIssuerAgent>().Add(new InvoiceIssuerAgent { AgentID = CompanyG, IssuerID = CompanyA });

            AddUser(db, Admin, (CompanySys, Naming.RoleID.ROLE_SYS));
            AddUser(db, ManagerA, (CompanyA, Naming.RoleID.ROLE_SELLER));
            AddUser(db, StaffA, (CompanyA, Naming.RoleID.資料稽核員));
            AddUser(db, ManagerB, (CompanyB, Naming.RoleID.ROLE_SELLER));
            AddUser(db, AgentG, (CompanyG, Naming.RoleID.ROLE_SELLER));
            AddUser(db, SharedAB, (CompanyA, Naming.RoleID.ROLE_SELLER), (CompanyB, Naming.RoleID.ROLE_SELLER));
            AddUser(db, NoRole);
            AddUser(db, SysInA, (CompanyA, Naming.RoleID.ROLE_SYS));
            db.SaveChanges();
            db.ChangeTracker.Clear();
        }

        private static void AddCompany(ApplicationDbContext db, int id, Naming.CategoryID category)
        {
            db.Set<Organization>().Add(new Organization { CompanyID = id, ReceiptNo = $"{id:00000000}", CompanyName = $"C{id}" });
            db.Set<OrganizationCategory>().Add(new OrganizationCategory { OrgaCateID = id, CompanyID = id, CategoryID = (int)category });
        }

        private static void AddUser(ApplicationDbContext db, int uid, params (int Company, Naming.RoleID Role)[] roles)
        {
            db.UserProfile.Add(new UserProfile { UID = uid, PID = $"user{uid}" });
            foreach (var (company, role) in roles)
            {
                db.Set<UserRole>().Add(new UserRole { UID = uid, OrgaCateID = company, RoleID = (int)role });
            }
        }
    }
}
