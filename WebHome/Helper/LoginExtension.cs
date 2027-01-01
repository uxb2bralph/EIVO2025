using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Web;
using Microsoft.AspNetCore.Http;  //Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using CommonLib.Utility;
using ModelCore.DataEntity;
using ModelCore.Locale;
using ModelCore.Helper;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Mvc;
using System.Threading.Tasks;
using ModelCore.Security;
using ModelCore.Security.MembershipManagement;
using ModelCore.DataEntityWrapper;
using WebHome.Infrastructure.Auditing;

namespace WebHome.Helper
{
    public static class LoginExtension
    {
        private const string StampClaim = "Stamp";
        private const string SignedOnKey = "LoginExtension.SignedOn";

        public static async Task SignOnAsync(this HttpContext context, UserProfileWrapper profile, bool remeberMe = true)
        {
            //帳密都輸入正確，ASP.net Core要多寫三行程式碼 
            Claim[] claims = new[] { new Claim("Name", profile.Entity.PID), new Claim(StampClaim, CredentialStamp.Create(profile.Entity, StampClaim)) }; //Key取名"Name"，在登入後的頁面，讀取登入者的帳號會用得到，自己先記在大腦
            ClaimsIdentity claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);//Scheme必填
            ClaimsPrincipal principal = new ClaimsPrincipal(claimsIdentity);

            //從組態讀取登入逾時設定
            double loginExpireMinute = Properties.Settings.Default.LoginExpireMinutes;
            //執行登入，相當於以前的FormsAuthentication.SetAuthCookie()
            await context.SignInAsync(principal,
                new AuthenticationProperties()
                {
                    IsPersistent = true, //IsPersistent = false：瀏覽器關閉立馬登出；IsPersistent = true 就變成常見的Remember Me功能
                                         //用戶頁面停留太久，逾期時間，在此設定的話會覆蓋Startup.cs裡的逾期設定
                    ExpiresUtc = DateTime.UtcNow.AddMinutes(loginExpireMinute)
                });

            context.ClearCache();
            context.SetCacheValue("userProfile", profile);
            context.Items[SignedOnKey] = true;

            var maxAge = remeberMe ? TimeSpan.FromDays(14) : TimeSpan.FromHours(24);
            context.Response.Cookies.Append("userID", CreateUserIDCookie(profile.Entity, DateTimeOffset.UtcNow + maxAge),
                new CookieOptions
                {
                    MaxAge = maxAge,
                });
        }

        /// <summary>userID Cookie 內容：加密的「PID|到期時間|戳記」。</summary>
        public static string CreateUserIDCookie(UserProfile item, DateTimeOffset expires)
        {
            var seconds = expires.ToUnixTimeSeconds();
            return $"{item.PID}|{seconds}|{CredentialStamp.Create(item, $"userID|{seconds}")}".EncryptData();
        }

        /// <summary>驗證 userID Cookie 的期限與戳記；不符（含舊格式）時回傳 null。</summary>
        public static UserProfileWrapper? ResolveUserIDCookie(string cookie, Func<string, UserProfileWrapper?> loadUser)
        {
            var value = cookie.DecryptData();
            var stampAt = value.LastIndexOf('|');
            var expiresAt = stampAt > 0 ? value.LastIndexOf('|', stampAt - 1) : -1;
            if (expiresAt <= 0
                || !long.TryParse(value[(expiresAt + 1)..stampAt], out var expires)
                || expires < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                return null;
            }

            var profile = loadUser(value[..expiresAt]);
            return CredentialStamp.IsValid(profile?.Entity, value[(stampAt + 1)..], $"userID|{expires}") ? profile : null;
        }

        /// <summary>每次請求比對登入 Cookie 的戳記；密碼已變更或帳號已停用時視為未登入。</summary>
        public static Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
        {
            var pid = context.Principal?.FindFirst("Name")?.Value;
            using UserProfileManager models = new UserProfileManager();
            var item = pid == null ? null : models.GetTable<UserProfile>().Where(u => u.PID == pid).FirstOrDefault();
            if (!CredentialStamp.IsValid(item, context.Principal?.FindFirst(StampClaim)?.Value, StampClaim))
            {
                context.RejectPrincipal();
            }
            return Task.CompletedTask;
        }


        public static void ClearCache(this HttpContext context)
        {
            HttpContextDataModelCache caching = new(context);
            caching.Clear();
        }


        public static void RemoveCache(this HttpContext context, String keyName)
        {
            context.SetCacheValue(keyName, null);
        }


        public static Object GetCacheValue(this HttpContext context, String keyName)
        {
            HttpContextDataModelCache caching = new(context);
            return caching[keyName];
        }

        public static void SetCacheValue(this HttpContext context, String keyName, Object value)
        {
            HttpContextDataModelCache caching = new(context);
            caching[keyName] = value;
        }

        public static async void Logout(this HttpContext context)
        {
            // 顯示登入頁時也會呼叫 Logout，只記錄原本已登入者
            if (context.User.Identity?.IsAuthenticated == true)
            {
                var pid = context.User.FindFirst("Name")?.Value;
                var profile = context.GetCacheValue("userProfile") as UserProfileWrapper;
                if (profile == null && !String.IsNullOrEmpty(pid))
                {
                    // Session 快取已過期（登入 Cookie 仍有效）：以 PID 補查 UID
                    try
                    {
                        profile = pid.getLoginUser();
                    }
                    catch (Exception ex)
                    {
                        ApplicationLogging.LoggerFactory.CreateLogger(typeof(LoginExtension))
                            .LogError(ex, ex.Message);
                    }
                }
                AuditTrail.LogSecurityEvent(context, AuditCategory.Logout, profile, pid);
            }

            context.Response.Cookies.Delete("userID");
            await context.SignOutAsync();
            context.ClearCache();
        }

        public static UserProfileWrapper GetUser(this HttpContext context)
        {
            var result = context.GetUserAsync();
            result.Wait();
            return result.Result;
        }

        public static async Task<UserProfileWrapper?> GetUserAsync(this HttpContext context)
        {
            UserProfileWrapper? profile = (UserProfileWrapper?)context.GetCacheValue("userProfile");
            // Session 快取本身不是登入憑證：須為本次請求剛登入，或與已驗證的登入 Cookie 為同一帳號
            if (profile != null && !context.Items.ContainsKey(SignedOnKey)
                && (context.User.Identity?.IsAuthenticated != true || context.User.FindFirst("Name")?.Value != profile.Entity.PID))
            {
                profile = null;
            }
            //CommonLib.Core.Utility.FileLogger.Logger.Debug("profile cache:" + (profile != null));
            if (profile == null)
            {
                if (context.User.Identity?.IsAuthenticated == true)
                {
                    //CommonLib.Core.Utility.FileLogger.Logger.Debug("Has Identity:" + context.User.Identity.Name);
                    profile = (context.User.Identity as ClaimsIdentity)?
                        .Claims.FirstOrDefault()?.Value.getLoginUser();
                }
                else
                {
                    var cookie = context.Request.Cookies["userID"];
                    if (!String.IsNullOrEmpty(cookie))
                    {
                        try
                        {
                            profile = ResolveUserIDCookie(cookie, getLoginUser);
                            if (profile != null)
                            {
                                await context.SignOnAsync(profile);
                                AuditTrail.LogSecurityEvent(context, AuditCategory.AutoLogin, profile, functionName: "記住我 Cookie");
                            }
                        }
                        catch (Exception ex)
                        {
                            ApplicationLogging.LoggerFactory.CreateLogger(typeof(LoginExtension))
                                .LogError(ex, ex.Message);
                            profile = null;
                        }
                    }
                }
                context.SetCacheValue("userProfile", profile);
            }
            return profile;
        }

        private static UserProfileWrapper? getLoginUser(this String pid)
        {
            using(UserProfileManager models = new UserProfileManager())
            {
                return models.GetUserProfileByPID(pid);
            }
        }

    }
}