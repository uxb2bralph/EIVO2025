using System;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Web;
using Microsoft.AspNetCore.Mvc;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Resource;
using ModelCore.Security;
using ModelCore.Security.MembershipManagement;
using ModelCore.DataEntityWrapper;
using WebHome.Infrastructure.Auditing;

namespace WebHome.Helper
{
    public class LoginHandler
    {
        private ControllerBase controller;
        public LoginHandler(ControllerBase controller)
        {
            //
            // TODO: Add constructor logic here
            //
            this.controller = controller;
        }

        public string? RedirectToAsLoginSuccessfully { get; set; }

        /// <summary>帳號密碼正確，但仍需有效的兩步驟驗證碼。</summary>
        public bool TwoFactorRequired { get; private set; }

        public bool ProcessLogin(string pid, string password, out string msg, out UserProfileWrapper? member, string? codeDigit = null)
        {
            string? twoFactorKey = null;
            if (!LoginThrottle.TryVerify(LoginThrottle.PasswordScope, pid, controller.HttpContext.Connection.RemoteIpAddress,
                () => VerifyPassword(pid, password, out twoFactorKey), out member))
            {
                msg = LoginThrottle.BlockedMessage;
                AuditTrail.LogSecurityEvent(controller.HttpContext, AuditCategory.LoginFailed, null, pid, "帳號密碼", msg);
                return false;
            }

            if (member != null && WebHome.Properties.AppSettings.Default.UseGoogleAuthenticator)
            {
                var error = TwoFactorLogin.Verify(member.Entity.PID, twoFactorKey, codeDigit, controller.HttpContext.Connection.RemoteIpAddress);
                if (error != null)
                {
                    TwoFactorRequired = true;
                    member = null;
                    msg = error;
                    AuditTrail.LogSecurityEvent(controller.HttpContext, AuditCategory.LoginFailed, null, pid, "帳號密碼(兩步驟驗證)", msg);
                    return false;
                }
            }

            bool auth = processLoginUsingRole(out msg, member, pid, "帳號密碼");
            //if (up != null)
            //{
            //   if (up.Profile.UserProfileStatus.CurrentLevel == (int)Naming.MemberStatusDefinition.Wait_For_Check)
            //   {
            //       up.CurrentSiteMenu = "WaitForCheckMenu.xml";
            //       msg = VirtualPathUtility.ToAbsolute("~/UserProfile/EditMySelf?forCheck=True");
            //   }
            //}
            return auth;
        }

        /// <summary>驗證帳號密碼並取回兩步驟驗證金鑰；獨立為 virtual 供單元測試替換。</summary>
        protected virtual UserProfileWrapper? VerifyPassword(string pid, string password, out string? twoFactorKey)
        {
            using UserProfileManager models = new UserProfileManager();
            var profile = UserProfileFactory.CreateInstance(models, pid, password);
            // 金鑰為延遲載入，須在 models 釋放前取回
            twoFactorKey = profile?.Entity.UserProfileExtension?.TwoFactorKey;
            return profile;
        }

        public bool ProcessLogin(string pid, out String msg)
        {
            using UserProfileManager models = new UserProfileManager();
            UserProfileWrapper? up = UserProfileFactory.CreateInstance(models, pid);
            return processLoginUsingRole(out msg, up, pid, "帳號(已驗證)");
        }

        //public bool NormalLogin(string pid)
        //{
        //    bool bAuth = false;

        //    UserProfileMember up = UserProfileFactory.CreateInstance(pid);
        //    if (up != null)	//new login
        //    {
        //        HttpContext.Current.Session.Add(WebKey.USER_PROFILE, up);
        //        bAuth = true;
        //    }

        //    if (bAuth)
        //    {
        //        string url = FormsAuthentication.GetRedirectUrl(pid, false);
        //        FormsAuthentication.SetAuthCookie(pid, false);

        //        if (url != null && url.Length > 0 && !url.EndsWith("default.aspx"))
        //        {
        //            System.Web.Security.FormsAuthentication.RedirectFromLoginPage(pid, false);
        //        }
        //        else
        //        {
        //            if (up.RoleIndex >= 0)
        //            {

        //            }
        //            else
        //            {
        //                bAuth = false;
        //            }
        //        }
        //    }

        //    return bAuth;

        //}


        public bool ProcessLogin(X509Certificate2 signerCert, out string msg)
        {
            UserProfileWrapper? up = UserProfileFactory.CreateInstance(signerCert);
            return processLoginUsingRole(out msg, up, signerCert.Subject, "憑證");
        }

        private bool processLoginUsingRole(out string? msg, UserProfileWrapper? up, string? loginId, string loginMethod)
        {
            bool auth = processLoginUsingRole(out msg, up);
            AuditTrail.LogSecurityEvent(controller.HttpContext,
                auth ? AuditCategory.Login : AuditCategory.LoginFailed,
                up, loginId, loginMethod, auth ? null : msg);
            return auth;
        }

        private bool processLoginUsingRole(out string? msg, UserProfileWrapper? up)
        {
            msg = null;
            bool bAuth = false;
            if (up != null)	//new login
            {
                var task =  controller.HttpContext.SignOnAsync(up);
                task.Wait();
                bAuth = true;
            }

            if (bAuth)
            {
                string? url = controller.Request.Query["ReturnUrl"];

                if (!String.IsNullOrEmpty(url) && !url.EndsWith("default.aspx") && controller.Url.IsLocalUrl(url))
                {
                    //System.Web.Security.FormsAuthentication.RedirectFromLoginPage(up.PID, false);
                    msg = url;
                }
                else if (up.Entity.UserProfileStatus.CurrentLevel == (int)Naming.MemberStatusDefinition.Wait_For_Check)
                {
                    up.CurrentSiteMenu = "WaitForCheckMenu.xml";
                    msg = VirtualPathUtility.ToAbsolute("~/UserProfile/EditMySelf?forCheck=True");
                }
                else
                {
                    if (up.RoleIndex >= 0)
                    {
                        if (String.IsNullOrEmpty(RedirectToAsLoginSuccessfully))
                        {
                            //HttpContext.Current.Response.Redirect("MainPage.aspx", true);
                            msg = "~/Home/MainPage";
                        }
                        else
                        {
                            //HttpContext.Current.Response.Redirect(RedirectToAsLoginSuccessfully, true);
                            msg = RedirectToAsLoginSuccessfully;
                        }
                    }
                    else
                    {
                        bAuth = false;
                        msg = "User role has not been approved!!";
                        //msg = "使用者角色尚未被核定!!";
                    }
                }
            }
            else
            {
                msg = "We could not find your information. Please sign in again";
                //msg = "系統找不到您的資料，請重新登入!!";
            }

            return bAuth;
        }
    }
}
