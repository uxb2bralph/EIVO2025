using CommonLib.Core.DataWork;
using Microsoft.Extensions.DependencyInjection;
using ModelCore.DataEntity;

namespace ModelCore.Portable
{
    /// <summary>
    /// 依呼叫端提供的 DbContext 建立 <see cref="IPortableDataService"/>。
    /// <para>專案未將 ApplicationDbContext 註冊於 DI（各處自行 new ModelSource / GenericDbContext），
    /// 且匯出匯入多在背景作業執行、不可沿用請求的 DbContext，
    /// 因此以 factory 註冊：由呼叫端決定 context 的生命週期，服務本身不持有或釋放 context。</para>
    /// </summary>
    public interface IPortableDataServiceFactory
    {
        IPortableDataService Create(ApplicationDbContext db);
        IPortableDataService Create(GenericDbContext<ApplicationDbContext> models);
    }

    internal sealed class PortableDataServiceFactory : IPortableDataServiceFactory
    {
        public IPortableDataService Create(ApplicationDbContext db) => new PortableDataService(db);
        public IPortableDataService Create(GenericDbContext<ApplicationDbContext> models) => new PortableDataService(models.DataContext);
    }

    public static class PortableServiceCollectionExtensions
    {
        /// <summary>註冊發票 / 折讓跨實例匯出匯入服務（<see cref="IPortableDataServiceFactory"/>，Singleton、無狀態）。</summary>
        public static IServiceCollection AddPortableDataServices(this IServiceCollection services)
        {
            services.AddSingleton<IPortableDataServiceFactory, PortableDataServiceFactory>();
            return services;
        }
    }
}
