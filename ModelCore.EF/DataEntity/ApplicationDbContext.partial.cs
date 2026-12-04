using CommonLib.Core.DataWork;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Text;

namespace ModelCore.DataEntity
{
    public partial class ApplicationDbContext
    {
        private readonly CommonLib.DataAccess.SqlLogger? _logWriter;

        private readonly String? _defaultConnectionString = ModelCore.Properties.AppSettings.Default.ConnectionString;
        public ApplicationDbContext()
        {
            if (CommonLib.Core.Properties.AppSettings.Default.SqlLog)
            {
                _logWriter = new CommonLib.DataAccess.SqlLogger { IgnoreSelect = CommonLib.Core.Properties.AppSettings.Default.SqlLogIgnoreSelect };
            }
        }
        public ApplicationDbContext(String? defaultConnectionString) : this()
        {
            _defaultConnectionString = defaultConnectionString;
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseSqlServer(_defaultConnectionString,
                sqlOptions => sqlOptions.CommandTimeout((int)TimeSpan.FromMinutes(30).TotalSeconds)
                    // 資料庫相容性層級 < 130 不支援 OPENJSON；避免 List.Contains() 被轉譯成 OPENJSON 而語法錯誤
                    .UseCompatibilityLevel(110))
            .LogTo((sql) =>
            {
                _logWriter?.WriteLine(sql);
            })
            .UseLazyLoadingProxies() // << 開啟 Lazy Loading Proxy
            // 資料異動稽核；未呼叫 EntityChangeInterceptor.Enable 的應用程式為 no-op
            .AddInterceptors(ModelCore.Auditing.EntityChangeInterceptor.Instance);

        public override void Dispose()
        {
            base.Dispose();
            _logWriter?.Dispose();
        }

        public virtual DbSet<UserActivityLog> UserActivityLog { get; set; }

        public virtual DbSet<EntityChangeLog> EntityChangeLog { get; set; }

        partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<UserActivityLog>(entity =>
            {
                entity.HasKey(e => e.LogID);

                entity.Property(e => e.LogTime).HasPrecision(3);
                entity.Property(e => e.PID).HasMaxLength(64);
                entity.Property(e => e.ClientIP).HasMaxLength(45).IsUnicode(false);
                entity.Property(e => e.UserAgent).HasMaxLength(512);
                entity.Property(e => e.HttpMethod).HasMaxLength(10).IsUnicode(false);
                entity.Property(e => e.Url).HasMaxLength(2048);
                entity.Property(e => e.Controller).HasMaxLength(128);
                entity.Property(e => e.Action).HasMaxLength(256);
                entity.Property(e => e.FunctionName).HasMaxLength(128);
                entity.Property(e => e.Category).HasMaxLength(32).IsUnicode(false);
                entity.Property(e => e.ResultInfo).HasMaxLength(1024);
                entity.Property(e => e.ErrorMessage).HasMaxLength(2048);
            });

            modelBuilder.Entity<EntityChangeLog>(entity =>
            {
                entity.HasKey(e => e.ChangeID);

                entity.Property(e => e.LogTime).HasPrecision(3);
                entity.Property(e => e.TableName).HasMaxLength(128);
                entity.Property(e => e.EntityKey).HasMaxLength(256);
                entity.Property(e => e.Operation).HasMaxLength(1).IsUnicode(false).IsFixedLength();
            });
        }
   
    }

}
