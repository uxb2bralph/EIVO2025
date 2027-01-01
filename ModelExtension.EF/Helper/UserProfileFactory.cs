using CommonLib.Core.DataWork;
using CommonLib.Utility;
using ModelCore.DataEntity;
using ModelCore.DataEntityWrapper;
using ModelCore.Properties;
using ModelCore.Resource;
using ModelCore.Security.MembershipManagement;
using System;
using System.Collections.Specialized;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Xml;

namespace ModelCore.Security.MembershipManagement
{

    /// <summary>
    /// Summary description for UserProfile.
    /// </summary>
    public static class UserProfileFactory
    {

        public static UserProfileWrapper? CreateInstance(UserProfileManager manager, int uid)
        {
            // try to create UserProfileManager with DI-provided ApplicationDbContext when available
            //var sp = WebHome.Startup.ServiceProvider;
            //if (sp != null)
            //{
            //    var db = sp.GetService(typeof(ModelCore.DataEntity.ApplicationDbContext)) as ModelCore.DataEntity.ApplicationDbContext;
            //    if (db != null)
            //    {
            //        using UserProfileManager manager = new UserProfileManager(new CommonLib.Core.DataWork.GenericDbContext<ModelCore.DataEntity.ApplicationDbContext>(db));
            //        return manager.GetUserProfile(uid);
            //    }
            //}

            return manager.GetUserProfile(uid);
        }

        public static UserProfileWrapper? CreateInstance(UserProfileManager manager,string pid, string password)
        {
            if (String.IsNullOrEmpty(password))
            {
                return null;
            }

            var profile = CreateInstance(manager, pid);
            if (profile == null)
            {
                PasswordSecurity.VerifyDummy(password);
                return null;
            }

            if (!profile.Entity.VerifyPassword(password, out bool needsUpgrade))
            {
                // 舊格式幾乎不耗時，補上等量運算，避免由回應時間推測帳號是否存在
                if (!PasswordSecurity.IsSalted(profile.Entity.Password2))
                {
                    PasswordSecurity.VerifyDummy(password);
                }
                return null;
            }

            if (needsUpgrade || !String.IsNullOrEmpty(profile.Entity.Password))
            {
                manager.UpgradePassword(profile.Entity,
                    needsUpgrade ? PasswordSecurity.Hash(password) : profile.Entity.Password2!);
            }

            return profile;
        }

        public static UserProfileWrapper? CreateInstance(UserProfileManager manager,string pid)
        {
            return manager.GetUserProfileByPID(pid);
        }

        public static UserProfileWrapper? CreateInstance(X509Certificate2 cert)
        {
            using UserProfileManager mgr = new UserProfileManager();
            return mgr.GetUserProfile(cert);
        }

        public static UserProfileWrapper? CreateInstance(Guid token)
        {
            using (UserProfileManager mgr = new UserProfileManager())
            {
               return mgr.GetUserProfile(token, ModelExtension.Properties.AppSettings.Default.SessionTimeout);
            }
        }
    }
}
