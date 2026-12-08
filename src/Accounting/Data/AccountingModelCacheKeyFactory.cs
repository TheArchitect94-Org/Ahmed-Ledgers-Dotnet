using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Accounting.Data;

/// <summary>
/// The cache key of <see cref="AccountingDbContext"/>'s model. The model depends on the table prefix and on the forex scale
/// (the precision and scale of the amounts), so those are part of the key. Entity Framework caches a model per context type
/// alone by default, which would give a second context the first context's table names.
/// </summary>
public sealed class AccountingModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <summary>The key for the model of the context. Contexts with equal keys share one model.</summary>
    /// <param name="context">The context. It must be an <see cref="AccountingDbContext"/> or a type derived from it.</param>
    /// <param name="designTime">Whether the model is built for the design-time tools.</param>
    public object Create(DbContext context, bool designTime)
    {
        var options = ((AccountingDbContext)context).AccountingOptions;
        return new ModelKey(context.GetType(), options.TablePrefix, options.ForexScale, designTime);
    }

    private readonly record struct ModelKey(Type ContextType, string TablePrefix, int ForexScale, bool DesignTime);
}
