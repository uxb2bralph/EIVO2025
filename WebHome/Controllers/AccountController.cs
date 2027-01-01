using System;
using WebHome.Infrastructure.Auditing;
using System.Collections.Generic;
using System.Data.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using Microsoft.AspNetCore.Mvc;
using System.Xml;

using WebHome.Helper;
using ModelCore.Models.ViewModel;
using WebHome.Models.ViewModel;

using WebHome.Properties;
using WebHome.Helper.Security.Authorization;
using ModelCore.DataEntity;
using ModelCore.DocumentManagement;
using ModelCore.Helper;
using ModelCore.InvoiceManagement;
using ModelCore.Locale;
using ModelCore.Schema.EIVO.B2B;
using ModelCore.Schema.TurnKey;
using ModelCore.Schema.TXN;

using CommonLib.Utility;
using CommonLib.Security.UseCrypto;
using Microsoft.AspNetCore.Authorization;
using ModelCore.Security.MembershipManagement;
using CommonLib.Core.AspNetMvc;
using Microsoft.AspNetCore.WebUtilities;
using ModelCore.Security;
using ModelCore.DataEntityWrapper;

namespace WebHome.Controllers
{
    public class AccountController : SampleController<InvoiceItem>
    {
        public AccountController(IServiceProvider serviceProvider) : base(serviceProvider)
        {

        }

        /// <summary>已通過密碼、等待兩步驟驗證碼的帳號；存於 Session，格式為「UID|到期時間」。</summary>
        private const string PendingTwoFactorKey = "PendingTwoFactor";

        private int? PendingTwoFactorUID
            => HttpContext.Session.GetString(PendingTwoFactorKey)?.Split('|') is [var uid, var expires]
                && long.Parse(expires) >= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                ? int.Parse(uid)
                : null;

        // GET: Account
        [HttpPost]
        [AllowAnonymous]
        public async Task<ActionResult> CbsLogin(CbsLoginViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            ViewBag.ModelState = this.ModelState;

            if (!ModelState.IsValid)
            {
                return View("~/Views/Account/CbsLogin.cshtml");
            }

            if(WebHome.Properties.AppSettings.Default.UseGoogleAuthenticator)
            {
                using UserProfileManager userManager = new UserProfileManager(models!);
                if (!LoginThrottle.TryVerify(LoginThrottle.PasswordScope, viewModel.PID, HttpContext.Connection.RemoteIpAddress,
                    () => UserProfileFactory.CreateInstance(userManager, viewModel.PID!, viewModel.Password!), out var profile))
                {
                    AuditTrail.LogSecurityEvent(HttpContext, AuditCategory.LoginFailed, null, viewModel.PID, "帳號密碼(兩步驟驗證)", LoginThrottle.BlockedMessage);
                    ModelState.AddModelError("PID", LoginThrottle.BlockedMessage);
                    return View("~/Views/Account/CbsLogin.cshtml");
                }

                if (profile == null)
                {
                    AuditTrail.LogSecurityEvent(HttpContext, AuditCategory.LoginFailed, null, viewModel.PID, "帳號密碼(兩步驟驗證)", "帳號或密碼錯誤");
                    ModelState.AddModelError("PID", "login failed !!");
                    return View("~/Views/Account/CbsLogin.cshtml");
                }

                var item = profile.LoadInstance(models!).PrepareTwoFactorKey(models!);
                HttpContext.Session.SetString(PendingTwoFactorKey,
                    $"{item.UID}|{DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()}");

                return View("~/Views/Account/TwoFactorLogin.cshtml", item);

            }

            LoginHandler login = new LoginHandler(this);
            String msg;
            if (!login.ProcessLogin(viewModel.PID!, viewModel.Password!, out msg, out UserProfileWrapper? member))
            {
                ModelState.AddModelError("PID", msg);
                return View("~/Views/Account/CbsLogin.cshtml");
            }

            if (member!.Entity.Expiration < DateTime.Today)
            {
                return View("~/Views/Account/ChangePassword.cshtml", member.Entity);
            }

            viewModel.ReturnUrl = viewModel.ReturnUrl.GetEfficientString();
            // 只接受站內路徑，避免登入後被導向外部網站
            return Redirect((Url.IsLocalUrl(viewModel.ReturnUrl) ? viewModel.ReturnUrl : msg) ?? "~/Account/CbsLogin");

        }

        [AllowAnonymous]
        public ActionResult CbsLogin()
        {
            //UserProfileWrapper profile = HttpContext.GetUser();
            //if (profile == null)
            //    return View();
            //else
            //    return processLogin(profile);
            this.HttpContext.Logout();

            return View("~/Views/Account/CbsLogin.cshtml");
        }

        [HttpPost]
        [AllowAnonymous]
        public ActionResult TwoFactorAuth([FromJsonOrForm] TwoFactorViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            // 只接受本次 Session 已通過密碼的帳號，不採用請求帶入的 UID / KeyID
            var uid = PendingTwoFactorUID;
            var item = uid == null ? null : models.GetTable<UserProfile>().Where(u => u.UID == uid).FirstOrDefault();
            if (item == null)
            {
                AuditTrail.LogSecurityEvent(HttpContext, AuditCategory.LoginFailed, null, null, "兩步驟驗證", "尚未通過密碼驗證或已逾時");
                ModelState.AddModelError("CodeDigit", "驗證逾時，請重新輸入帳號密碼!!");
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            var error = TwoFactorLogin.Verify(item.PID, item.UserProfileExtension?.TwoFactorKey, viewModel.CodeDigit, HttpContext.Connection.RemoteIpAddress);
            if (error != null)
            {
                AuditTrail.LogSecurityEvent(HttpContext, AuditCategory.LoginFailed, null, item.PID, "兩步驟驗證", error);
                ModelState.AddModelError("CodeDigit", error);
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            HttpContext.Session.Remove(PendingTwoFactorKey);
            LoginHandler login = new LoginHandler(this);
            String msg;
            if (!login.ProcessLogin(item.PID, out msg))
            {
                ModelState.AddModelError("CodeDigit", "login failed !!");
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            return new JavaScriptResult($"window.location.href = '{VirtualPathUtility.ToAbsolute(msg ?? "~/Account/CbsLogin")}';");

        }


        // GET: Account
        [HttpPost]
        [AllowAnonymous]
        public async Task<ActionResult> Login(LoginViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            var result = await CbsLogin(viewModel);
            if (!ModelState.IsValid)
            {
                return View("~/Views/Account/Login.cshtml");
            }
            else
            {
                return result;
            }
        }

        [HttpPost]
        [AllowAnonymous]
        public async Task<ActionResult> LoginToProcess([FromJsonOrForm] CbsLoginViewModel viewModel)
        {
            if (viewModel == null)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            _ = await CbsLogin(viewModel);
            return Json(new { result = ModelState.IsValid });
        }

        [AllowAnonymous]
        public ActionResult Login()
        {
            ViewBag.ViewModel = new LoginViewModel { };
            ViewResult result = (ViewResult)CbsLogin();
            if (ModelExtension.Properties.AppSettings.Default.EIVO_Service != 0)
                result.ViewName = "~/Views/Account/Login.cshtml";
            return result;
        }

        public ActionResult ForgetPassword()
        {
            return View("~/Views/Account/ForgetPassword.cshtml");
        }

        public ActionResult CommitToResetPass(LoginViewModel viewModel)
        {
            ViewBag.ViewModel = viewModel;
            ViewBag.ModelState = this.ModelState;

            if (!ModelState.IsValid)
            {
                return View("ForgetPassword");
            }

            // 先限制來源再查帳號，一併避免大量試探帳號是否存在
            if (!LoginThrottle.TryAcquireMail(HttpContext.Connection.RemoteIpAddress))
            {
                ModelState.AddModelError("PID", LoginThrottle.MailBlockedMessage);
                return View("ForgetPassword");
            }

            var item = models.GetTable<UserProfile>().Where(u => u.PID == viewModel.PID).FirstOrDefault();
            if (item != null && LoginThrottle.TryAcquireMail("reset", item.UID))
            {
                SendResetPassword(item);
            }

            // 帳號不存在、已達寄送上限與已寄出都回覆相同訊息，避免試探帳號是否存在
            return View("ForgetPassword", model: "若帳號存在，重設密碼信件將寄至登記的信箱!!");

        }

        /// <summary>為已驗證身分的帳號簽發登入憑證；獨立為 virtual 供單元測試替換。</summary>
        protected virtual bool SignInVerifiedUser(string pid) => new LoginHandler(this).ProcessLogin(pid, out _);

        /// <summary>寄送重設密碼信；獨立為 virtual，避免單元測試實際寄信。</summary>
        protected virtual void SendResetPassword(UserProfile item) => item.NotifyToResetPassword();



        public async Task<ActionResult> CaptchaImgAsync([FromQuery] String code)
        {

            string captcha = Encoding.Default.GetString(AppResource.Instance.Decrypt(Convert.FromBase64String(code)));

            Response.Clear();
            Response.ContentType = "image/Png";
            using (Bitmap bmp = new Bitmap(120, 30))
            {
                int x1 = 0;
                int y1 = 0;
                int x2 = 0;
                int y2 = 0;
                int x3 = 0;
                int y3 = 0;
                int intNoiseWidth = 25;
                int intNoiseHeight = 15;
                using (Graphics g = Graphics.FromImage(bmp))
                {

                    //設定字型
                    using (Font font = new Font("Courier New", 16, FontStyle.Bold))
                    {

                        //設定圖片背景
                        g.Clear(Color.CadetBlue);

                        //產生雜點
                        for (int i = 0; i < 100; i++)
                        {
                            x1 = ValidityAgent.RANDOM.Next(0, bmp.Width);
                            y1 = ValidityAgent.RANDOM.Next(0, bmp.Height);
                            bmp.SetPixel(x1, y1, Color.DarkGreen);
                        }

                        using (Pen pen = new Pen(Brushes.Gray))
                        {
                            //產生擾亂弧線
                            for (int i = 0; i < 15; i++)
                            {
                                x1 = ValidityAgent.RANDOM.Next(bmp.Width - intNoiseWidth);
                                y1 = ValidityAgent.RANDOM.Next(bmp.Height - intNoiseHeight);
                                x2 = ValidityAgent.RANDOM.Next(1, intNoiseWidth);
                                y2 = ValidityAgent.RANDOM.Next(1, intNoiseHeight);
                                x3 = ValidityAgent.RANDOM.Next(0, 45);
                                y3 = ValidityAgent.RANDOM.Next(-270, 270);
                                g.DrawArc(pen, x1, y1, x2, y2, x3, y3);
                            }
                        }

                        //把GenPassword()方法換成你自己的密碼產生器，記得把產生出來的密碼存起來日後才能與user的輸入做比較。

                        g.DrawString(captcha, font, Brushes.Black, 3, 3);

                        using (FileBufferingWriteStream output = new FileBufferingWriteStream())
                        {
                            bmp.Save(output, ImageFormat.Png);
                            await output.DrainBufferAsync(Response.Body);
                        }

                        await Response.Body.FlushAsync();

                        //context.
                    }
                }
            }

            return new EmptyResult();
        }

        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS,Naming.RoleID.ROLE_SELLER })]
        public ActionResult AccountIndex([FromJsonOrForm] UserAccountQueryViewModel viewModel, bool? showTab)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            ViewBag.ShowTab = showTab;

            var profile = HttpContext.GetUser();
            if(profile.IsSystemAdmin())
            {

            }
            else
            {
                if (!viewModel.SellerID.HasValue)
                {
                    viewModel.SellerID = profile.CurrentUserRole.OrganizationCategory.CompanyID;
                }
            }

            return View("~/Views/Account/AccountIndex.cshtml");
        }

        [AuthorizedSysAdmin()]
        public ActionResult SystemAccountIndex([FromJsonOrForm] UserAccountQueryViewModel viewModel, bool? showTab)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;
            ViewBag.ShowTab = showTab;

            viewModel.QueryAction = "InquireSystemAccount";

            return View("~/Views/Account/AccountIndex.cshtml");
        }

        [RoleAuthorize(new Naming.RoleID[] { Naming.RoleID.ROLE_SYS, Naming.RoleID.ROLE_SELLER })]
        public ActionResult Inquire([FromJsonOrForm] UserAccountQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            var profile = HttpContext.GetUser();

            ViewBag.ViewModel = viewModel;
            IQueryable<UserProfile> items = models.GetTable<UserProfile>();

            if (viewModel.SellerID.HasValue)
            {
                if (!profile.CanQueryUsersOf(models!, viewModel.SellerID.Value))
                {
                    return View("~/Views/Shared/AlertMessage.cshtml", model: "無權查詢此營業人的帳號!!");
                }

                items = items.FilterByOrganization(models, viewModel.SellerID.Value);
            }
            else if (!profile.IsSystemAdmin())
            {
                items = items.FilterByOrganization(models, profile.CurrentUserRole.OrganizationCategory.CompanyID);
            }

            viewModel.PID = viewModel.PID.GetEfficientString();
            if (viewModel.PID!=null)
            {
                items = items.Where(u => u.PID.StartsWith(viewModel.PID));
            }
            viewModel.UserName = viewModel.UserName.GetEfficientString();
            if (viewModel.UserName!=null)
            {
                items = items.Where(u => u.UserName.Contains(viewModel.UserName));
            }
            if (viewModel.RoleID.HasValue)
            {
                items = (new UserProfileManager(models)).GetUserByUserRole(items, (int)viewModel.RoleID);
            }

            if (viewModel.LevelID.HasValue)
            {
                items = items.Where(u => u.UserProfileStatus.CurrentLevel == viewModel.LevelID);
            }

            viewModel.PageSize = viewModel.PageSize.HasValue && viewModel.PageSize > 0 
                ? viewModel.PageSize.Value 
                : ModelCore.Properties.AppSettings.Default.PageSize;
            
            if (viewModel.PageIndex.HasValue)
            {
                viewModel.PageIndex -= 1;
                return View("~/Views/Account/Module/ItemList.cshtml", items);
            }
            else
            {
                viewModel.PageIndex = 0;
                return View("~/Views/Account/Module/QueryResult.cshtml", items);
            }
        }

        [AuthorizedSysAdmin()]
        public ActionResult InquireSystemAccount([FromJsonOrForm] UserAccountQueryViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewResult result = (ViewResult)Inquire(viewModel);
            IQueryable<UserProfile> items = (IQueryable<UserProfile>)result.Model;
            items = items.Where(u => u.UserRole.Any(r => r.RoleID == (int)Naming.RoleID.ROLE_SYS));

            return View(result.ViewName, items);
        }

        [Authorize]
        public ActionResult DataItem([FromJsonOrForm] int? id)
        {
            var item = models!.GetTable<UserProfile>().Where(d => d.UID == id).FirstOrDefault();

            if (item == null)
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "帳號資料錯誤!!");
            }

            // 啟用／停用皆經由此處取得帳號，未授權時不會取得 UserProfile
            if (!HttpContext.GetUser().CanManageUser(models, item.UID))
            {
                return View("~/Views/Shared/AlertMessage.cshtml", model: "無權維護此帳號!!");
            }

            return View("~/Views/Account/Module/DataItem.cshtml", item);

        }

        [Authorize]
        public ActionResult SendConfirmation([FromJsonOrForm] int? id)
        {
            var item = models.GetTable<UserProfile>().Where(u => u.UID == id).FirstOrDefault();
            if (item != null)
            {
                if (!HttpContext.GetUser().CanManageUser(models!, item.UID))
                {
                    return View("~/Views/Shared/AlertMessage.cshtml", model: "無權維護此帳號!!");
                }

                if (!LoginThrottle.TryAcquireMail("activate", item.UID))
                {
                    return View("~/Views/Shared/AlertMessage.cshtml", model: LoginThrottle.MailBlockedMessage);
                }

                SendActivation(item);
                return View("~/Views/Shared/AlertMessage.cshtml", model: "確認信已送出!!");
            }

            return View("~/Views/Shared/AlertMessage.cshtml", model: "帳號資料錯誤!!");
        }

        /// <summary>寄送啟用確認信；獨立為 virtual，避免單元測試實際寄信。</summary>
        protected virtual void SendActivation(UserProfile item) => item.NotifyToActivate();

        [Authorize]
        public ActionResult Deactivate([FromJsonOrForm] int? id)
        {
            ViewResult result = (ViewResult)DataItem(id);
            var item = result.Model as UserProfile;
            if (item != null)
            {
                item.LevelID = (int)Naming.MemberStatusDefinition.Mark_To_Delete;
                models.SubmitChanges();
            }

            return result;
        }

        [Authorize]
        public ActionResult Activate([FromJsonOrForm] int? id)
        {
            ViewResult result = (ViewResult)DataItem(id);
            var item = result.Model as UserProfile;
            if (item != null)
            {
                item.LevelID = (int)Naming.MemberStatusDefinition.Checked;
                models.SubmitChanges();
            }

            return result;
        }

        [Authorize]
        public ActionResult DeleteItem([FromJsonOrForm] int? id)
        {
            var item = models.GetTable<UserProfile>().Where(d => d.UID == id).FirstOrDefault();

            if (item == null)
            {
                return Json(new { result = false, message = "帳號資料錯誤!!" });
            }

            if (!HttpContext.GetUser().CanManageUser(models!, item.UID))
            {
                return Json(new { result = false, message = "帳號非所屬會員使用者!!" });
            }

            try
            {
                models.GetTable<UserProfile>().Remove(item);
                models.SubmitChanges();
            }
            catch(Exception ex)
            {
                return Json(new { result = false, message = ex.Message });
            }

            return Json(new { result = true });

        }

        [AllowAnonymous]
        public ActionResult CBESignUp([FromJsonOrForm] OrganizationViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            Organization item = null;
            if (viewModel.KeyID != null)
            {
                viewModel.CompanyID = viewModel.DecryptKeyValue();
                item = models.GetTable<Organization>().Where(u => u.CompanyID == viewModel.CompanyID).FirstOrDefault();
            }

            viewModel.ApplyFromModel(item);

            ViewBag.ViewModel = viewModel;
            return View("~/Views/Organization/CBE_SignUp.cshtml", item);
        }

        public ActionResult CommitCBESignUp([FromJsonOrForm] OrganizationViewModel viewModel)
        {
            if (viewModel == null || !ModelState.IsValid)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            if (viewModel.KeyID != null)
            {
                viewModel.CompanyID = viewModel.DecryptKeyValue();
            }

            viewModel.SettingInvoiceType = Naming.InvoiceTypeDefinition.一般稅額計算之電子發票;
            Organization item = viewModel.CommitOrganizationViewModel(models, ModelState);

            if (item == null)
            {
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            return Json(new { result = true });

        }

        public ActionResult ChangeLanguage([FromJsonOrForm] String lang)
        {
            var cLang = lang.GetEfficientString() ?? Settings.Default.DefaultUILanguage;
            Response.Cookies.Append("cLang", cLang);
            return Json(new { result = true, message = System.Globalization.CultureInfo.CurrentCulture.Name });
        }

        public ActionResult Error()
        {
            return View("~/Views/Shared/Error.cshtml");
        }

        public ActionResult CommitPassword([FromJsonOrForm] UserProfileViewModel viewModel)
        {
            if (viewModel == null)
            {
                return Json(new { result = false, message = ModelState.ErrorMessage() });
            }

            ViewBag.ViewModel = viewModel;

            var profile = HttpContext.GetUser();
            if (profile == null)
            {
                return View("~/Views/Shared/AlertMessageDialog.cshtml", "資料錯誤，請重新登入!!");
            }

            UserProfile item = profile.LoadInstance(models!);
            viewModel.PID = item?.PID;

            viewModel.UserProfileValueCheck(profile, ModelState);

            if (!ModelState.IsValid)
            {
                ViewBag.ModelState = this.ModelState;
                return View("~/Views/Shared/ReportInputError.cshtml");
            }

            item!.UpdatePassword(viewModel);
            // 一併作廢尚未使用的重設密碼連結
            if (item.ResetUserPassword != null)
            {
                models!.GetTable<ResetUserPassword>().Remove(item.ResetUserPassword);
            }
            models!.SubmitChanges();
            // 舊的登入憑證已隨密碼變更失效，為目前的使用者重新簽發
            SignInVerifiedUser(item.PID);
            return new JavaScriptResult($"alert('密碼變更完成!!'); window.location.href = '{VirtualPathUtility.ToAbsolute("~/Home/MainPage")}';");
        }


    }
}