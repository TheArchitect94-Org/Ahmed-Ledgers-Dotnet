using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Accounting.Data;

/// <summary>The cache key of <see cref="AccountingDbContext"/>'s model.</summary>
public sealed class AccountingModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <summary>The key for the model of the context.</summary>
    public object Create(DbContext context, bool designTime)
    {
        var options = ((AccountingDbContext)context).AccountingOptions;
        return new ModelKey(context.GetType(), options.TablePrefix, options.ForexScale, designTime);
    }

    private readonly record struct ModelKey(Type ContextType, string TablePrefix, int ForexScale, bool DesignTime);
}
