using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Linq;
using System.Data.SqlClient;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web;
using Microsoft.AspNetCore.Mvc;



using ClosedXML.Excel;
using WebHome.Helper;
using WebHome.Models;
using WebHome.Models.ViewModel;
using ModelCore.Models.ViewModel;
using WebHome.Properties;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Security;
using ModelCore.Locale;

using CommonLib.Utility;
using WebHome.Helper.Security.Authorization;
using ModelCore.Helper;
using ModelCore.Helper;
using Microsoft.AspNetCore.Authorization;

namespace WebHome.Controllers
{
   
    public class UserProfileController : SampleController<InvoiceItem>
    {
        public UserProfileController(IServiceProvider serviceProvider) : base(serviceProvider)
        {
        }

        [HttpGet]
        [Authorize]
        public ActionResult EditMySelf(bool? forCheck)
        {
            var profile = HttpContext.GetUser();
            UserProfileViewModel viewModel = new UserProfileViewModel
            {
                WaitForCheck = forCheck,
                EditMySelf = true,
            };

            var item = models.GetTable<UserProfile>().Where(u => u.PID == profile.Entity.PID).FirstOrDefault();

            if (item != null)
            {
                viewModel.KeyID = item.UID.EncryptKey();
                viewModel.PID = item.PID;
                viewModel.UserName = item.UserName;
                viewModel.EMail = item.EMail;
                viewModel.Address = item.Address;
                viewModel.Phone = item.Phone;
                viewModel.MobilePhone = item.MobilePhone;
                viewModel.Phone2 = item.Phone2;
                viewModel.SellerID = item.UserRole.FirstOrDefault()?.OrganizationCategory.CompanyID;
            }

            ViewBag.ViewModel = viewModel;
            return View(viewModel);
        }

        [Authorize]
        public ActionResult EditItem(UserProfileViewModel viewModel)
        {
            if (!HttpContext.GetUser().CanEditUser(models!, viewModel.UID))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "無權維護此帳號!!");
            }

            return LoadEditItem(viewModel);
        }

        /// <summary>載入帳號編輯資料；呼叫端須先確認授權。</summary>
        private ViewResult LoadEditItem(UserProfileViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            var item = models.GetTable<UserProfile>().Where(u => u.UID == viewModel.UID).FirstOrDefault();

            if (item != null)
            {
                viewModel.KeyID = item.UID.EncryptKey();
                viewModel.PID = item.PID;
                viewModel.UserName = item.UserName;
                viewModel.EMail = item.EMail;
                viewModel.Address = item.Address;
                viewModel.Phone = item.Phone;
                viewModel.MobilePhone = item.MobilePhone;
                viewModel.Phone2 = item.Phone2;
                viewModel.RoleID = (Naming.RoleID?)item.UserRole.Select(r => r.RoleID).FirstOrDefault();
            }

            return View("~/Views/UserProfile/EditUserProfile.cshtml", model:item);
        }

        [AllowAnonymous]
        public ActionResult ActivateAccount([FromJsonOrForm] UserProfileViewModel viewModel)
        {
            return ResetPassword(viewModel);
        }

        [AllowAnonymous]
        public ActionResult ResetPassword([FromJsonOrForm] UserProfileViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            // 匿名端點：只能以信件連結中的 ResetID 識別帳號，不可採用請求帶入的 UID，
            // 否則任何人指定 UID 即可登入他人帳號。
            var reset = viewModel.ResetID.HasValue
                ? models.GetTable<ResetUserPassword>().Where(r => r.ResetID == viewModel.ResetID).FirstOrDefault()
                : null;
            if (reset == null || ModelCore.Security.ResetLink.IsExpired(reset.ResetID) || !ConsumeResetLink(reset))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "連結已失效或逾期，請重新申請!!");
            }

            viewModel.UID = reset.UID;
            ViewResult result = LoadEditItem(viewModel);
            UserProfile item = result.Model as UserProfile;
            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            if (SignInVerifiedUser(item.PID))
            {
                viewModel.WaitForCheck = true;
                return View("EditMySelf", item);
            }
            else
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }
        }

        /// <summary>作廢連結，僅能使用一次；同時開啟同一連結時只有一個請求會成功。</summary>
        private bool ConsumeResetLink(ResetUserPassword reset)
        {
            try
            {
                models!.GetTable<ResetUserPassword>().Remove(reset);
                models.SubmitChanges();
                return true;
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
            {
                return false;
            }
        }

        /// <summary>寫入已通過授權的帳號資料；獨立為 virtual 供單元測試替換（內含原生 SQL）。</summary>
        protected virtual UserProfile? SaveUserProfile(UserProfileViewModel viewModel, UserProfileWrapper profile)
            => viewModel.CommitUserProfileViewModel(models!, ModelState, profile);

        /// <summary>登入已由 ResetID 驗證身分的帳號；獨立為 virtual 供單元測試替換。</summary>
        protected virtual bool SignInVerifiedUser(string pid)
            => new LoginHandler(this).ProcessLogin(pid, out _);

        //[RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        [Authorize]
        public ActionResult Commit([FromJsonOrForm] UserProfileViewModel viewModel)
        {
            if (viewModel == null)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (!String.IsNullOrEmpty(viewModel.KeyID))
            {
                viewModel.UID = viewModel.DecryptKeyValue();
            }

            var profile = HttpContext.GetUser();
            if (!profile.CanCommitUserProfile(models!, viewModel))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "無權維護此帳號!!");
            }

            var (signedInUid, signedInPid) = (profile.Entity.UID, profile.Entity.PID);
            UserProfile item = SaveUserProfile(viewModel, profile);

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = this.ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            if (item == null)
            {
                item = models.GetTable<UserProfile>().Where(u => u.UID == viewModel.UID).FirstOrDefault();
            }

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料錯誤!!");
            }

            // 變更自己的密碼或帳號後，舊的登入憑證已失效，重新簽發
            if (item.UID == signedInUid && (!String.IsNullOrEmpty(viewModel.Password) || item.PID != signedInPid))
            {
                SignInVerifiedUser(item.PID);
            }

            if (viewModel.WaitForCheck == true)
            {
                return View("~/Views/UserProfile/AccountChecked.cshtml");
            }
            else
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "資料已修改!!");
            }
        }

    }
}