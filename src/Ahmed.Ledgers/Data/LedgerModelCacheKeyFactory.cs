using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Ahmed.Ledgers.Data;

/// <summary>The cache key of <see cref="LedgerDbContext"/>'s model.</summary>
public sealed class LedgerModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <summary>The key for the model of the context.</summary>
    public object Create(DbContext context, bool designTime)
    {
        var options = ((LedgerDbContext)context).LedgerOptions;
        return new ModelKey(context.GetType(), options.TablePrefix, options.ForexScale, designTime);
    }

    private readonly record struct ModelKey(Type ContextType, string TablePrefix, int ForexScale, bool DesignTime);
}
