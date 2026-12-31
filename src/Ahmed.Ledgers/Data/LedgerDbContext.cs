using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Data;

/// <summary>Supplies the signed-in user and their entity to the library.</summary>
public interface ILedgerUserContext
{
    string? UserId { get; }

    long? EntityId { get; }
}

/// <summary>The default user context: no user, so queries are not scoped to an entity.</summary>
public sealed class AnonymousLedgerUserContext : ILedgerUserContext
{
    public string? UserId => null;
    public long? EntityId => null;
}

/// <summary>The database context.</summary>
public class LedgerDbContext : DbContext
{
    /// <summary>Name of the global filter that scopes queries to the current entity.</summary>
    public const string EntityFilter = "AccountingEntity";

    /// <summary>Name of the global filter that hides soft deleted records.</summary>
    public const string SoftDeleteFilter = "AccountingSoftDelete";

    private readonly ILedgerUserContext _user;

    public LedgerDbContext(DbContextOptions options, LedgerOptions ledgerOptions, ILedgerUserContext? userContext = null)
        : base(options)
    {
        LedgerOptions = ledgerOptions;
        _user = userContext ?? new AnonymousLedgerUserContext();
    }

    /// <summary>The library configuration.</summary>
    public LedgerOptions LedgerOptions { get; }

    /// <summary>Keys the cached model by the options it is built from.</summary>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, LedgerModelCacheKeyFactory>();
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
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<Tax> Taxes => Set<Tax>();
    public DbSet<AppliedTax> AppliedTaxes => Set<AppliedTax>();
    public DbSet<EntryLine> Lines => Set<EntryLine>();
    public DbSet<Entry> Entries => Set<Entry>();
    public DbSet<Posting> Postings => Set<Posting>();
    public DbSet<Settlement> Settlements => Set<Settlement>();
    public DbSet<Balance> Balances => Set<Balance>();
    public DbSet<Period> Periods => Set<Period>();
    public DbSet<PeriodRate> PeriodRates => Set<PeriodRate>();
    public DbSet<Translation> Translations => Set<Translation>();
    public DbSet<Tombstone> Tombstones => Set<Tombstone>();
    public DbSet<SourceDocument> SourceDocuments => Set<SourceDocument>();
    public DbSet<EntryDocument> EntryDocuments => Set<EntryDocument>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyAccountingModel(LedgerOptions);

        // Named query filters, so that each can be bypassed on its own.
        FilterSoftDeletes<Entity>(modelBuilder);
        FilterEntityAndSoftDeletes<Currency>(modelBuilder);
        FilterEntityAndSoftDeletes<ExchangeRate>(modelBuilder);
        FilterEntityAndSoftDeletes<Category>(modelBuilder);
        FilterEntityAndSoftDeletes<Account>(modelBuilder);
        FilterEntityAndSoftDeletes<CostCentre>(modelBuilder);
        FilterEntityAndSoftDeletes<Party>(modelBuilder);
        FilterEntityAndSoftDeletes<Tax>(modelBuilder);
        FilterEntityAndSoftDeletes<EntryLine>(modelBuilder);
        FilterEntityAndSoftDeletes<Entry>(modelBuilder);
        FilterEntityAndSoftDeletes<Posting>(modelBuilder);
        FilterEntityAndSoftDeletes<Settlement>(modelBuilder);
        FilterEntityAndSoftDeletes<Balance>(modelBuilder);
        FilterEntityAndSoftDeletes<Period>(modelBuilder);
        FilterEntityAndSoftDeletes<PeriodRate>(modelBuilder);
        FilterEntityAndSoftDeletes<Translation>(modelBuilder);
        FilterEntityAndSoftDeletes<Tombstone>(modelBuilder);
        FilterEntityAndSoftDeletes<SourceDocument>(modelBuilder);
        FilterEntityAndSoftDeletes<EntryDocument>(modelBuilder);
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

    /// <summary>Runs the save pipeline (validation, defaults, numbering, staged lines and settlements, soft deletes and recycling) and then saves.</summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await LedgerPipeline.PrepareAsync(this, cancellationToken).ConfigureAwait(false);
        QueueAddedPostings();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);

        // New posting rows have ids now, so they can be hashed. The hashes are saved in a second batch.
        if (PendingPostingHashes.Count > 0)
        {
            await Poster.HashPendingAsync(this, cancellationToken).ConfigureAwait(false);
            result += await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Synchronous save.</summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        LedgerPipeline.PrepareAsync(this, default).GetAwaiter().GetResult();
        QueueAddedPostings();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        if (PendingPostingHashes.Count > 0)
        {
            Poster.HashPendingAsync(this, default).GetAwaiter().GetResult();
            result += base.SaveChanges(acceptAllChangesOnSuccess);
        }

        return result;
    }

    internal List<Posting> PendingPostingHashes { get; } = [];

    private void QueueAddedPostings()
    {
        var queued = new HashSet<Posting>(PendingPostingHashes, ReferenceEqualityComparer.Instance);
        foreach (var tracked in ChangeTracker.Entries<Posting>())
        {
            if (tracked.State == EntityState.Added && queued.Add(tracked.Entity))
            {
                PendingPostingHashes.Add(tracked.Entity);
            }
        }
    }
}
