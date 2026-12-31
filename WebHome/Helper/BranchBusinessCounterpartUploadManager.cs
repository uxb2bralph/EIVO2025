using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Web;


using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Locale;
using ModelCore.UploadManagement;
using CommonLib.Utility;
using WebHome.Properties;
using CommonLib.Core.DataWork;
using ModelCore.Helper;
using ModelCore.Security;

namespace WebHome.Helper
{
    public class BranchBusinessCounterpartUploadManager : CsvUploadManager<ApplicationDbContext, OrganizationBranch, ItemUpload<OrganizationBranch>>
    {
        public BranchBusinessCounterpartUploadManager() : base() {

        }
        public BranchBusinessCounterpartUploadManager(GenericDbContext<ApplicationDbContext> manager)
            : base(manager)
        {
        }

        public Naming.InvoiceCenterBusinessType BusinessType { get; set; }

        /// <summary>執行匯入的使用者；既有帳號須在其管理範圍內才可變更角色。</summary>
        public UserProfileWrapper? Importer { get; set; }

        private int? _masterID;
        private List<UserProfile> _userList;

        public int? MasterID
        {
            get
            {
                return _masterID;
            }
            set
            {
                _masterID = value;
            }
        }

        public override void ParseData(UserProfile userProfile, string fileName, System.Text.Encoding encoding)
        {
            _userProfile = userProfile;
            if (!_masterID.HasValue)
                _masterID = _userProfile.UserRole.FirstOrDefault()?.OrganizationCategory.CompanyID;
            base.ParseData(userProfile, fileName, encoding);
        }

        protected override void initialize()
        {
            __COLUMN_COUNT = 6;
            _userList = new List<UserProfile>();
        }

        protected override void doSave()
        {
            this.SubmitChanges();

            var enterprise = this.GetTable<Organization>().Where(o => o.CompanyID == _masterID)
                .FirstOrDefault().EnterpriseGroupMember.FirstOrDefault();

            String subject = (enterprise != null ? enterprise.Enterprise.EnterpriseName : "") + " 會員啟用認證信";

            ThreadPool.QueueUserWorkItem(p =>
            {
                foreach (var u in _userList)
                {
                    try
                    {
                        u.NotifyToActivate();

                    }
                    catch (Exception ex)
                    {
                        CommonLib.Core.Utility.FileLogger.Logger.Warn("［" + subject + "］傳送失敗,原因 => " + ex.Message);
                        CommonLib.Core.Utility.FileLogger.Logger.Error(ex);
                    }
                }
            });
        }

        protected override bool validate(ItemUpload<OrganizationBranch> item)
        {
            String[] column = item.Columns;

            if (string.IsNullOrEmpty(column[0]))
            {
                item.Status = String.Join("、", item.Status, "營業人名稱格式錯誤");
                _bResult = false;
            }

            if (column[1].Length > 8 || !column[1].ValidateString(20))
            {
                item.Status = String.Join("、", item.Status, "統編格式錯誤");
                _bResult = false;
            }
            else if (column[1].Length == 0)
            {
                column[1] = "0000000000";
            }
            else if (column[1].Length < 8)
            {
                column[1] = ("0000000" + column[1]).Right(8);
            }

            //if (string.IsNullOrEmpty(column[2]) || !ValidityAgent.ValidateString(column[2], 16))
            //{
            //    item.Status = String.Join("、", item.Status, "聯絡人電子郵件格式錯誤");
            //    _bResult = false;
            //}

            //if (string.IsNullOrEmpty(column[3]))
            //{
            //    item.Status = String.Join("、", item.Status, "地址格式錯誤");
            //    _bResult = false;
            //}

            //if (string.IsNullOrEmpty(column[4]))
            //{
            //    item.Status = String.Join("、", item.Status, "電話格式錯誤");
            //    _bResult = false;
            //}

            if (string.IsNullOrEmpty(column[5]))
            {
                item.Status = String.Join("、", item.Status, "店號錯誤");
                _bResult = false;
            }

            item.Entity = this.EntityList.Where(o => o.BranchNo == column[5]).FirstOrDefault();
            if (item.Entity != null)
            {
                if (item.Entity.Company.ReceiptNo != column[1])
                {
                    if (item.Entity.Company.OrganizationBranch.Count == 1)
                    {
                        int relativeID = item.Entity.CompanyID;
                        this.DeleteAllOnSubmit<BusinessRelationship>(r => r.MasterID == _masterID && r.RelativeID == relativeID);
                    }
                    int branchID = item.Entity.BranchID;
                    this.DeleteAllOnSubmit<OrganizationBranch>(b => b.BranchID == branchID);
                    item.Entity = null;
                }
            }

            if(item.Entity == null)     //新的分店
            {
                item.Entity = new OrganizationBranch
                {
                    BranchNo = column[5]
                };
                this.GetTable<OrganizationBranch>().Add(item.Entity);

                var orgItem = _items.Where(i => i.Entity.Company.ReceiptNo == column[1])
                    .Select(i => i.Entity.Company).FirstOrDefault();

                if (orgItem == null)
                {
                    orgItem = this.GetTable<Organization>().Where(o => o.ReceiptNo == column[1]).FirstOrDefault();
                }

                if(orgItem==null)       //新的相對營業人
                {

                    orgItem = new Organization
                    {
                        OrganizationStatus = new OrganizationStatus
                        {
                            CurrentLevel = (int)Naming.MemberStatusDefinition.Checked
                        },
                        OrganizationExtension = new OrganizationExtension { }
                    };

                    this.GetTable<Organization>().Add(orgItem);

                    var relationship = new BusinessRelationship
                    {
                        Relative = orgItem,
                        BusinessID = (int)BusinessType,
                        MasterID = _masterID.Value,
                        CurrentLevel = (int)Naming.MemberStatusDefinition.Checked
                    };
                    orgItem.BusinessRelationshipRelative.Add(relationship);

                    var orgaCate = new OrganizationCategory
                    {
                        Company = orgItem,
                        CategoryID = (int)Naming.CategoryID.COMP_E_INVOICE_B2C_BUYER
                    };
                    orgItem.OrganizationCategory.Add(orgaCate);

                    orgItem.OrganizationBranch.Add(item.Entity);
                    item.Entity.Company = orgItem;

                    checkUser(item, orgaCate, column[5]);

                }
                else
                {
                    if(!orgItem.BusinessRelationshipRelative.ToList().Any(r=>r.MasterID==_masterID))
                    {
                        var relation = new BusinessRelationship
                        {
                            Relative = orgItem,
                            BusinessID = (int)BusinessType,
                            MasterID = _masterID.Value,
                            CurrentLevel = (int)Naming.MemberStatusDefinition.Checked
                        };
                        this.GetTable<BusinessRelationship>().Add(relation);
                        orgItem.BusinessRelationshipRelative.Add(relation);
                    }

                    var orgaCate = orgItem.OrganizationCategory.ToList()
                        .Where(c => c.CategoryID == (int)Naming.CategoryID.COMP_E_INVOICE_B2C_BUYER).FirstOrDefault();

                    if (orgaCate == null)
                    {
                        orgaCate = new OrganizationCategory
                        {
                            CategoryID = (int)Naming.CategoryID.COMP_E_INVOICE_B2C_BUYER,
                            Company = orgItem
                        };

                        this.GetTable<OrganizationCategory>().Add(orgaCate);
                        orgItem.OrganizationCategory.Add(orgaCate);
                    }

                    //var currentUser = checkUser(column, orgaCate, column[5].GetEfficientString() ?? column[1]);
                    //currentUser.Phone = column[4];
                    //currentUser.EMail = column[2];
                    //currentUser.Address = column[3];

                    orgItem.OrganizationBranch.Add(item.Entity);
                    item.Entity.Company = orgItem;

                    checkUser(item, orgaCate, column[5]);
                }

            }


            item.Entity.BranchName = column[0];
            item.Entity.ContactEmail = column[2];
            item.Entity.Addr = column[3];
            item.Entity.Phone = column[4];

            item.Entity.Company.CompanyName = column[0];
            item.Entity.Company.ReceiptNo = column[1];
            item.Entity.Company.ContactEmail = column[2];
            item.Entity.Company.Addr = column[3];
            item.Entity.Company.Phone = column[4];
            if (item.Entity.Company.OrganizationExtension == null)
            {
                item.Entity.Company.OrganizationExtension = new OrganizationExtension { };
            }
            item.Entity.Company.OrganizationExtension.CustomerNo = column[5];

            return _bResult;
        }

        private UserProfile? checkUser(ItemUpload<OrganizationBranch> item, OrganizationCategory orgaCate,String pid)
        {
            String[] column = item.Columns;

            // 店號空白的資料列已標示錯誤，不建立使用者（空白密碼也無法雜湊）
            if (string.IsNullOrEmpty(pid))
            {
                return null;
            }

            var userProfile = this.GetTable<UserProfile>().Where(u => u.PID == pid).FirstOrDefault();
            if (userProfile == null)
            {
                userProfile = new UserProfile
                {
                    PID = pid,
                    Phone = column[4],
                    EMail = column[2],
                    Address = column[3],
                    Password2 = PasswordSecurity.Hash(pid),
                    UserProfileExtension = new UserProfileExtension
                    {
                        IDNo = column[1]
                    },
                    UserProfileStatus = new UserProfileStatus
                    {
                        CurrentLevel = (int)Naming.MemberStatusDefinition.Wait_For_Check
                    }
                };

                userProfile.MailID = userProfile.EMail.GetEfficientString()?
                    .Split(';', ',', ',')?[0];

                _userList.Add(userProfile);

            }
            else if (!canReassign(userProfile.UID))
            {
                item.Status = String.Join("、", item.Status, "店號與其他使用者的帳號相同");
                _bResult = false;
                return null;
            }
            else
            {
                this.DeleteAllOnSubmit<UserRole>(r => r.UID == userProfile.UID);
            }

            this.GetTable<UserRole>().Add(new UserRole
            {
                RoleID = (int)Naming.RoleID.分店相對營業人,
                UserProfile = userProfile,
                OrganizationCategory = orgaCate
            });

            return userProfile;
        }

        /// <summary>
        /// 可否將既有帳號改派至匯入的分店：匯入者有權管理的帳號，
        /// 或只屬於本主營業人專屬相對營業人的分店帳號（分店變更統編時）。
        /// </summary>
        private bool canReassign(int uid)
        {
            if (Importer.CanManageUser(this, uid))
            {
                return true;
            }

            var roles = this.GetTable<UserRole>().Where(r => r.UID == uid)
                .Select(r => new { r.RoleID, r.OrganizationCategory.CompanyID }).ToList();
            if (roles.Count == 0 || roles.Any(r => r.RoleID != (int)Naming.RoleID.分店相對營業人))
            {
                return false;
            }

            var companies = roles.Select(r => r.CompanyID).Distinct().ToList();
            var masters = this.GetTable<BusinessRelationship>().Where(b => companies.Contains(b.RelativeID))
                .Select(b => new { b.RelativeID, b.MasterID }).ToList();
            return companies.All(c => masters.Any(m => m.RelativeID == c))
                && masters.All(m => m.MasterID == _masterID);
        }
    }
}