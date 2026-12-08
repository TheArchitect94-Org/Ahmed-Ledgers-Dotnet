using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Accounting.Models;

namespace Accounting.Data;

/// <summary>
/// Supplies the signed-in user and their entity to the library. The library uses it to scope queries to the current
/// entity, default the entity of new records and record who recycled a record.
/// </summary>
public interface IAccountingUserContext
{
    /// <summary>The user's identifier, or null when there is no signed-in user.</summary>
    string? UserId { get; }

    /// <summary>The user's entity, or null to disable entity scoping.</summary>
    long? EntityId { get; }
}

/// <summary>The default user context: no user, so queries are not scoped to an entity.</summary>
public sealed class AnonymousAccountingUserContext : IAccountingUserContext
{
    public string? UserId => null;
    public long? EntityId => null;
}

/// <summary>
/// The database context. Derive from it to add your own sets, or use it directly. It applies the model, the
/// entity and soft delete query filters, and the save pipeline that validates and posts records on
/// <see cref="DbContext.SaveChangesAsync(CancellationToken)"/>.
/// </summary>
public class AccountingDbContext : DbContext
{
    /// <summary>Name of the global filter that scopes queries to the current entity. Bypass it with <c>IgnoreQueryFilters(new[] { AccountingDbContext.EntityFilter })</c>.</summary>
    public const string EntityFilter = "AccountingEntity";

    /// <summary>Name of the global filter that hides soft deleted records. Bypass it with <c>IgnoreQueryFilters(new[] { AccountingDbContext.SoftDeleteFilter })</c>.</summary>
    public const string SoftDeleteFilter = "AccountingSoftDelete";

    private readonly IAccountingUserContext _user;

    public AccountingDbContext(DbContextOptions options, AccountingOptions accountingOptions, IAccountingUserContext? userContext = null)
        : base(options)
    {
        AccountingOptions = accountingOptions;
        _user = userContext ?? new AnonymousAccountingUserContext();
    }

    /// <summary>The library configuration.</summary>
    public AccountingOptions AccountingOptions { get; }

    /// <summary>
    /// Keys the cached model by the options it is built from, so contexts with different table prefixes or forex scales in
    /// one process each get their own model. A derived context that overrides this method must call
    /// <c>base.OnConfiguring</c>, or it loses that key and shares the first model built for its type.
    /// </summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, AccountingModelCacheKeyFactory>();
    }

    /// <summary>The entity records are scoped to, or null when unscoped.</summary>
    public long? CurrentEntityId => _user.EntityId;

    /// <summary>The signed-in user's id, or null.</summary>
    public string? CurrentUserId => _user.UserId;

    public DbSet<Entity> Entities => Set<Entity>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Vat> Vats => Set<Vat>();
    public DbSet<AppliedVat> AppliedVats => Set<AppliedVat>();
    public DbSet<LineItem> LineItems => Set<LineItem>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Ledger> Ledgers => Set<Ledger>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<Balance> Balances => Set<Balance>();
    public DbSet<ReportingPeriod> ReportingPeriods => Set<ReportingPeriod>();
    public DbSet<ClosingRate> ClosingRates => Set<ClosingRate>();
    public DbSet<ClosingTransaction> ClosingTransactions => Set<ClosingTransaction>();
    public DbSet<RecycledObject> RecycledObjects => Set<RecycledObject>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyAccountingModel(AccountingOptions);

        // Named query filters, so that each can be bypassed on its own.
        FilterSoftDeletes<Entity>(modelBuilder);
        FilterEntityAndSoftDeletes<Currency>(modelBuilder);
        FilterEntityAndSoftDeletes<ExchangeRate>(modelBuilder);
        FilterEntityAndSoftDeletes<Category>(modelBuilder);
        FilterEntityAndSoftDeletes<Account>(modelBuilder);
        FilterEntityAndSoftDeletes<Vat>(modelBuilder);
        FilterEntityAndSoftDeletes<LineItem>(modelBuilder);
        FilterEntityAndSoftDeletes<Transaction>(modelBuilder);
        FilterEntityAndSoftDeletes<Ledger>(modelBuilder);
        FilterEntityAndSoftDeletes<Assignment>(modelBuilder);
        FilterEntityAndSoftDeletes<Balance>(modelBuilder);
        FilterEntityAndSoftDeletes<ReportingPeriod>(modelBuilder);
        FilterEntityAndSoftDeletes<ClosingRate>(modelBuilder);
        FilterEntityAndSoftDeletes<ClosingTransaction>(modelBuilder);
        FilterEntityAndSoftDeletes<RecycledObject>(modelBuilder);
    }

    private void FilterSoftDeletes<T>(ModelBuilder modelBuilder) where T : class
    {
        modelBuilder.Entity<T>().HasQueryFilter(SoftDeleteFilter, e => EF.Property<DateTime?>(e, "DeletedAt") == null);
    }

    private void FilterEntityAndSoftDeletes<T>(ModelBuilder modelBuilder) where T : class
    {
        modelBuilder.Entity<T>().HasQueryFilter(EntityFilter,
            e => CurrentEntityId == null || EF.Property<long>(e, "EntityId") == CurrentEntityId);
        modelBuilder.Entity<T>().HasQueryFilter(SoftDeleteFilter, e => EF.Property<DateTime?>(e, "DeletedAt") == null);
    }

    /// <summary>
    /// Runs the save pipeline (validation, defaults, numbering, staged line items and assignments, soft deletes and
    /// recycling) and then saves.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await AccountingPipeline.PrepareAsync(this, cancellationToken).ConfigureAwait(false);
        QueueAddedLedgers();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);

        // New ledger rows have ids now, so they can be hashed. The hashes are saved in a second batch.
        if (PendingLedgerHashes.Count > 0)
        {
            await LedgerPoster.HashPendingAsync(this, cancellationToken).ConfigureAwait(false);
            result += await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Synchronous save. It runs the async pipeline to completion, so prefer <see cref="DbContext.SaveChangesAsync(CancellationToken)"/>.</summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AccountingPipeline.PrepareAsync(this, default).GetAwaiter().GetResult();
        QueueAddedLedgers();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        if (PendingLedgerHashes.Count > 0)
        {
            LedgerPoster.HashPendingAsync(this, default).GetAwaiter().GetResult();
            result += base.SaveChanges(acceptAllChangesOnSuccess);
        }

        return result;
    }

    /// <summary>Ledger rows added and waiting for their hash (hashed after the next save assigns their ids).</summary>
    internal List<Ledger> PendingLedgerHashes { get; } = [];

    /// <summary>
    /// Queues every ledger row being added for hashing, whether posting queued it or it was added directly, as upstream's
    /// <c>Ledger::save</c> hashes every row it saves. A row is queued once.
    /// </summary>
    private void QueueAddedLedgers()
    {
        var queued = new HashSet<Ledger>(PendingLedgerHashes, ReferenceEqualityComparer.Instance);
        foreach (var entry in ChangeTracker.Entries<Ledger>())
        {
            if (entry.State == EntityState.Added && queued.Add(entry.Entity))
            {
                PendingLedgerHashes.Add(entry.Entity);
            }
        }
    }
}
