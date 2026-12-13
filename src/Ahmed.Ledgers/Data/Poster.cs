using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Data;

internal static class Poster
{
    internal static async Task PostAsync(LedgerDbContext db, Entry entry, CancellationToken ct)
    {
        var entity = await db.RequireEntityAsync(entry.EntityId, ct);
        var exchangeRate = await db.Unscoped<ExchangeRate>()
            .FirstAsync(r => r.Id == entry.ExchangeRateId, ct);
        var rate = exchangeRate.Rate;

        var lines = await db.Unscoped<EntryLine>()
            .Where(l => l.EntryId == entry.Id && l.DeletedAt == null)
            .Include(l => l.AppliedTaxes.OrderBy(a => a.Id))
            .ThenInclude(a => a.Tax)
            .OrderBy(l => l.Id)
            .ToListAsync(ct);

        var now = PeriodMath.ToSecond(DateTime.Now);

        // Replace existing posting rows: they are soft deleted.
        await db.Unscoped<Posting>()
            .Where(l => l.EntryId == entry.Id && l.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeletedAt, now), ct);

        var rows = new List<Posting>();
        var context = new PostingContext(entry, rate, now, entity.Id, entry.CurrencyId);
        if (entry.Compound)
        {
            PostCompound(context, entry.CompoundSides(), rows);
        }
        else
        {
            foreach (var item in lines)
            {
                PostBasic(context, item, rows);
            }
        }

        foreach (var row in rows)
        {
            db.Postings.Add(row);
            db.PendingPostingHashes.Add(row);
        }
    }

    internal static void AddForexRows(LedgerDbContext db, Settlement settlement, Entry entry, Entity entity, long reportingCurrencyId,
        decimal entryRate, decimal clearedRate)
    {
        var rateDifference = Math.Round(entryRate - clearedRate, db.LedgerOptions.ForexScale, MidpointRounding.AwayFromZero);
        if (rateDifference == 0 || settlement.ForexAccountId is null)
        {
            return;
        }

        var credited = entry.Credited;
        var (post, counter) = (credited && rateDifference < 0) || (!credited && rateDifference > 0)
            ? (Side.Credit, Side.Debit)
            : (Side.Debit, Side.Credit);

        var postRow = new Posting
        {
            EntityId = entity.Id,
            EntryId = entry.Id,
            CurrencyId = reportingCurrencyId,
            PostingDate = PeriodMath.ToSecond(settlement.SettlementDate),
            Side = post,
            CostCentreId = entry.CostCentreId,
            PartyId = entry.PartyId,
            Amount = Math.Abs(rateDifference) * settlement.Amount,
            PostAccountId = entry.AccountId,
            CounterAccountId = settlement.ForexAccountId.Value,
            Rate = 1m,
            CreatedAt = PeriodMath.ToSecond(DateTime.Now),
            UpdatedAt = PeriodMath.ToSecond(DateTime.Now),
        };
        var counterRow = new Posting
        {
            EntityId = entity.Id,
            EntryId = entry.Id,
            CurrencyId = reportingCurrencyId,
            PostingDate = PeriodMath.ToSecond(settlement.SettlementDate),
            Side = counter,
            PartyId = entry.PartyId,
            Amount = Math.Abs(rateDifference) * settlement.Amount,
            PostAccountId = settlement.ForexAccountId.Value,
            CounterAccountId = entry.AccountId,
            Rate = 1m,
            CreatedAt = PeriodMath.ToSecond(DateTime.Now),
            UpdatedAt = PeriodMath.ToSecond(DateTime.Now),
        };

        db.Postings.Add(postRow);
        db.Postings.Add(counterRow);
        db.PendingPostingHashes.Add(postRow);
        db.PendingPostingHashes.Add(counterRow);
    }

    private sealed record PostingContext(Entry Entry, decimal Rate, DateTime Now, long EntityId, long CurrencyId);

    private static (Side Post, Side Counter) Sides(Entry entry) =>
        entry.Credited ? (Side.Credit, Side.Debit) : (Side.Debit, Side.Credit);

    // The cost centre is the one of the side that postAccountId belongs to: the entry's for its main account, the line's for its account.
    private static Posting NewRow(PostingContext context, Side side, long postAccountId, long counterAccountId, decimal amount, long? lineId, long? taxId,
        long? costCentreId) =>
        new()
        {
            EntityId = context.EntityId,
            EntryId = context.Entry.Id,
            CurrencyId = context.CurrencyId,
            PostingDate = PeriodMath.ToSecond(context.Entry.EntryDate),
            Side = side,
            PostAccountId = postAccountId,
            CounterAccountId = counterAccountId,
            LineId = lineId,
            TaxId = taxId,
            CostCentreId = costCentreId,
            PartyId = context.Entry.PartyId,
            Amount = amount,
            Rate = context.Rate,
            CreatedAt = context.Now,
            UpdatedAt = context.Now,
        };

    private static void PostBasic(PostingContext context, EntryLine item, List<Posting> rows)
    {
        var entry = context.Entry;
        var (post, counter) = Sides(entry);

        // The line amount: the main account on the entry's side, the line account on the other.
        var amount = item.NetAmount * context.Rate;
        rows.Add(NewRow(context, post, entry.AccountId, item.AccountId, amount, item.Id, null, entry.CostCentreId));
        rows.Add(NewRow(context, counter, item.AccountId, entry.AccountId, amount, item.Id, null, item.CostCentreId));

        foreach (var applied in item.AppliedTaxes.OrderBy(a => a.Id))
        {
            var taxAccountId = applied.Tax?.AccountId;
            if (taxAccountId is null)
            {
                // Zero rated tax has no account and is not posted.
                continue;
            }

            var taxPostAccount = item.TaxInclusive ? item.AccountId : entry.AccountId;
            var taxPostCostCentre = item.TaxInclusive ? item.CostCentreId : entry.CostCentreId;
            var taxAmount = applied.Amount * context.Rate;
            rows.Add(NewRow(context, post, taxPostAccount, taxAccountId.Value, taxAmount, item.Id, applied.TaxId, taxPostCostCentre));
            rows.Add(NewRow(context, counter, taxAccountId.Value, taxPostAccount, taxAmount, item.Id, applied.TaxId, null));
        }
    }

    private static void PostCompound(PostingContext context,
        (List<(long AccountId, long? CostCentreId, decimal Amount)> Credit, List<(long AccountId, long? CostCentreId, decimal Amount)> Debit) entries,
        List<Posting> rows)
    {
        var credits = entries.Credit.ToList();
        var debits = entries.Debit.ToList();

        Allocate(context, credits, debits, Side.Credit, rows);
        Allocate(context, debits, entries.Credit.ToList(), Side.Debit, rows);
    }

    private static void Allocate(PostingContext context, List<(long AccountId, long? CostCentreId, decimal Amount)> posts,
        List<(long AccountId, long? CostCentreId, decimal Amount)> counters, Side side, List<Posting> rows)
    {
        var counterIndex = 0;
        var counterAmounts = counters.ToList();
        foreach (var post in posts)
        {
            var remaining = post.Amount;
            while (remaining != 0)
            {
                if (counterIndex >= counterAmounts.Count)
                {
                    throw new UnbalancedEntry();
                }

                var counter = counterAmounts[counterIndex];
                if (counter.Amount > remaining)
                {
                    rows.Add(NewRow(context, side, post.AccountId, counter.AccountId, remaining * context.Rate, null, null, post.CostCentreId));
                    counterAmounts[counterIndex] = (counter.AccountId, counter.CostCentreId, counter.Amount - remaining);
                    remaining = 0;
                }
                else
                {
                    rows.Add(NewRow(context, side, post.AccountId, counter.AccountId, counter.Amount * context.Rate, null, null, post.CostCentreId));
                    remaining -= counter.Amount;
                    counterIndex++;
                }
            }
        }
    }

    /// <summary>The version prefix of the posting hash payload.</summary>
    internal const string HashVersion = "accounting-chain/v2";

    internal static string ComputeHash(LedgerOptions options, Posting row, bool hasPrevious, string? previousHash)
    {
        var payload = HashPayload(options, row, hasPrevious, previousHash);
        return Convert.ToHexString(CryptographicOperations.HashData(options.HashingAlgorithm, Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    /// <summary>The hash payload of a row: version, previous hash or seed, then the row's fields joined by <c>|</c>.</summary>
    internal static string HashPayload(LedgerOptions options, Posting row, bool hasPrevious, string? previousHash)
    {
        options.EnsureHashingConfigured();
        var previous = hasPrevious ? previousHash ?? "" : options.HashSeed!;
        var amountFormat = "F" + options.ForexScale.ToString(CultureInfo.InvariantCulture);
        return string.Join("|",
            HashVersion,
            previous,
            row.Id.ToString(CultureInfo.InvariantCulture),
            row.EntityId.ToString(CultureInfo.InvariantCulture),
            row.EntryId.ToString(CultureInfo.InvariantCulture),
            row.PostingDate.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            row.CurrencyId.ToString(CultureInfo.InvariantCulture),
            row.LineId?.ToString(CultureInfo.InvariantCulture) ?? "",
            row.TaxId?.ToString(CultureInfo.InvariantCulture) ?? "",
            row.PostAccountId.ToString(CultureInfo.InvariantCulture),
            row.CounterAccountId.ToString(CultureInfo.InvariantCulture),
            row.Side == Side.Debit ? "D" : "C",
            row.Amount.ToString(amountFormat, CultureInfo.InvariantCulture),
            row.Rate.ToString(amountFormat, CultureInfo.InvariantCulture),
            row.CostCentreId?.ToString(CultureInfo.InvariantCulture) ?? "");
    }

    internal static async Task<(bool Found, string? Hash)> PreviousAsync(LedgerDbContext db, long id, Dictionary<long, Posting> batch, CancellationToken ct)
    {
        var previousId = id - 1;
        if (batch.TryGetValue(previousId, out var inBatch))
        {
            return (db.CurrentEntityId is null || inBatch.EntityId == db.CurrentEntityId, inBatch.Hash);
        }

        var stored = await db.Postings.AsNoTracking()
            .Where(x => x.Id == previousId)
            .Select(x => new { x.Hash })
            .FirstOrDefaultAsync(ct);
        return (stored is not null, stored?.Hash);
    }

    internal static async Task HashPendingAsync(LedgerDbContext db, CancellationToken ct)
    {
        if (db.PendingPostingHashes.Count == 0)
        {
            return;
        }

        var pending = db.PendingPostingHashes.Where(l => l.Id > 0).OrderBy(l => l.Id).ToList();
        db.PendingPostingHashes.Clear();
        if (pending.Count == 0)
        {
            return;
        }

        db.LedgerOptions.EnsureHashingConfigured();
        var hashed = new Dictionary<long, Posting>();
        foreach (var row in pending)
        {
            var previous = await PreviousAsync(db, row.Id, hashed, ct);
            row.Hash = ComputeHash(db.LedgerOptions, row, previous.Found, previous.Hash);
            hashed[row.Id] = row;
        }
    }

    internal static async Task<bool> HasIntegrityAsync(LedgerDbContext db, long entryId, CancellationToken ct)
    {
        db.LedgerOptions.EnsureHashingConfigured();
        // Read from the database, not the change tracker: a row changed outside the context must not match its tracked copy
        var rows = await db.Unscoped<Posting>().AsNoTracking()
            .Where(l => l.EntryId == entryId && l.DeletedAt == null)
            .OrderBy(l => l.Id)
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            if (!await RowVerifiesAsync(db, row, ct))
            {
                return false;
            }
        }

        return true;
    }

    internal static async Task<bool> RowVerifiesAsync(LedgerDbContext db, Posting row, CancellationToken ct)
    {
        var previous = await PreviousAsync(db, row.Id, new Dictionary<long, Posting>(), ct);
        var expected = ComputeHash(db.LedgerOptions, row, previous.Found, previous.Hash);
        return string.Equals(expected, row.Hash, StringComparison.Ordinal);
    }
}
