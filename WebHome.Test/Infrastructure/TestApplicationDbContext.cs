using Microsoft.EntityFrameworkCore;
using ModelCore.DataEntity;

namespace WebHome.Test.Infrastructure
{
    /// <summary>
    /// 測試用 DbContext：沿用 ApplicationDbContext 的模型設定，
    /// 但改用 EF Core InMemory（並保留 Lazy Loading Proxy，與正式環境行為一致）。
    /// 相同 <paramref name="databaseName"/> 的實例共用同一份資料。
    /// </summary>
    public class TestApplicationDbContext : ApplicationDbContext
    {
        private readonly string _databaseName;

        public TestApplicationDbContext(string databaseName)
        {
            _databaseName = databaseName;
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder
                .UseInMemoryDatabase(_databaseName)
                .UseLazyLoadingProxies();
    }
}
