using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Data;

internal static class LedgerPoster
{
    internal static async Task PostAsync(AccountingDbContext db, Transaction transaction, CancellationToken ct)
    {
        var entity = await db.RequireEntityAsync(transaction.EntityId, ct);
        var exchangeRate = await db.Unscoped<ExchangeRate>()
            .FirstAsync(r => r.Id == transaction.ExchangeRateId, ct);
        var rate = exchangeRate.Rate;

        var lineItems = await db.Unscoped<LineItem>()
            .Where(l => l.TransactionId == transaction.Id && l.DeletedAt == null)
            .Include(l => l.AppliedVats.OrderBy(a => a.Id))
            .ThenInclude(a => a.Vat)
            .OrderBy(l => l.Id)
            .ToListAsync(ct);

        var now = Periods.ToSecond(DateTime.Now);

        // Replace existing ledger rows: they are soft deleted, as Ledger::post does.
        await db.Unscoped<Ledger>()
            .Where(l => l.TransactionId == transaction.Id && l.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeletedAt, now), ct);

        var rows = new List<Ledger>();
        var context = new PostingContext(transaction, rate, now, entity.Id, transaction.CurrencyId);
        if (transaction.Compound)
        {
            PostCompound(context, transaction.GetCompoundEntries(), rows);
        }
        else
        {
            foreach (var item in lineItems)
            {
                PostBasic(context, item, rows);
            }
        }

        foreach (var row in rows)
        {
            db.Ledgers.Add(row);
            db.PendingLedgerHashes.Add(row);
        }
    }

    internal static void AddForexRows(AccountingDbContext db, Assignment assignment, Transaction transaction, Entity entity, long reportingCurrencyId,
        decimal transactionRate, decimal clearedRate)
    {
        var rateDifference = Math.Round(transactionRate - clearedRate, db.AccountingOptions.ForexScale, MidpointRounding.AwayFromZero);
        if (rateDifference == 0 || assignment.ForexAccountId is null)
        {
            return;
        }

        var credited = transaction.Credited;
        var (post, folio) = (credited && rateDifference < 0) || (!credited && rateDifference > 0)
            ? (EntryType.Credit, EntryType.Debit)
            : (EntryType.Debit, EntryType.Credit);

        var postRow = new Ledger
        {
            EntityId = entity.Id,
            TransactionId = transaction.Id,
            CurrencyId = reportingCurrencyId,
            PostingDate = Periods.ToSecond(assignment.AssignmentDate),
            EntryType = post,
            Amount = Math.Abs(rateDifference) * assignment.Amount,
            PostAccountId = transaction.AccountId,
            FolioAccountId = assignment.ForexAccountId.Value,
            Rate = 1m,
            CreatedAt = Periods.ToSecond(DateTime.Now),
            UpdatedAt = Periods.ToSecond(DateTime.Now),
        };
        var folioRow = new Ledger
        {
            EntityId = entity.Id,
            TransactionId = transaction.Id,
            CurrencyId = reportingCurrencyId,
            PostingDate = Periods.ToSecond(assignment.AssignmentDate),
            EntryType = folio,
            Amount = Math.Abs(rateDifference) * assignment.Amount,
            PostAccountId = assignment.ForexAccountId.Value,
            FolioAccountId = transaction.AccountId,
            Rate = 1m,
            CreatedAt = Periods.ToSecond(DateTime.Now),
            UpdatedAt = Periods.ToSecond(DateTime.Now),
        };

        db.Ledgers.Add(postRow);
        db.Ledgers.Add(folioRow);
        db.PendingLedgerHashes.Add(postRow);
        db.PendingLedgerHashes.Add(folioRow);
    }

    private sealed record PostingContext(Transaction Transaction, decimal Rate, DateTime Now, long EntityId, long CurrencyId);

    private static (EntryType Post, EntryType Folio) Sides(Transaction transaction) =>
        transaction.Credited ? (EntryType.Credit, EntryType.Debit) : (EntryType.Debit, EntryType.Credit);

    private static Ledger NewRow(PostingContext context, EntryType entryType, long postAccountId, long folioAccountId, decimal amount, long? lineItemId, long? vatId) =>
        new()
        {
            EntityId = context.EntityId,
            TransactionId = context.Transaction.Id,
            CurrencyId = context.CurrencyId,
            PostingDate = Periods.ToSecond(context.Transaction.TransactionDate),
            EntryType = entryType,
            PostAccountId = postAccountId,
            FolioAccountId = folioAccountId,
            LineItemId = lineItemId,
            VatId = vatId,
            Amount = amount,
            Rate = context.Rate,
            CreatedAt = context.Now,
            UpdatedAt = context.Now,
        };

    private static void PostBasic(PostingContext context, LineItem item, List<Ledger> rows)
    {
        var transaction = context.Transaction;
        var (post, folio) = Sides(transaction);

        // The line item amount: the main account on the transaction's side, the line account on the other.
        var amount = item.NetAmount * context.Rate;
        rows.Add(NewRow(context, post, transaction.AccountId, item.AccountId, amount, item.Id, null));
        rows.Add(NewRow(context, folio, item.AccountId, transaction.AccountId, amount, item.Id, null));

        foreach (var applied in item.AppliedVats.OrderBy(a => a.Id))
        {
            var vatAccountId = applied.Vat?.AccountId;
            if (vatAccountId is null)
            {
                // Zero rated VAT has no account and is not posted.
                continue;
            }

            var vatPostAccount = item.VatInclusive ? item.AccountId : transaction.AccountId;
            var vatAmount = applied.Amount * context.Rate;
            rows.Add(NewRow(context, post, vatPostAccount, vatAccountId.Value, vatAmount, item.Id, applied.VatId));
            rows.Add(NewRow(context, folio, vatAccountId.Value, vatPostAccount, vatAmount, item.Id, applied.VatId));
        }
    }

    private static void PostCompound(PostingContext context, (List<(long AccountId, decimal Amount)> Credit, List<(long AccountId, decimal Amount)> Debit) entries, List<Ledger> rows)
    {
        var credits = entries.Credit.ToList();
        var debits = entries.Debit.ToList();

        Allocate(context, credits, debits, EntryType.Credit, rows);
        Allocate(context, debits, entries.Credit.ToList(), EntryType.Debit, rows);
    }

    private static void Allocate(PostingContext context, List<(long AccountId, decimal Amount)> posts,
        List<(long AccountId, decimal Amount)> folios, EntryType entryType, List<Ledger> rows)
    {
        var folioIndex = 0;
        var folioAmounts = folios.ToList();
        foreach (var post in posts)
        {
            var remaining = post.Amount;
            while (remaining != 0)
            {
                if (folioIndex >= folioAmounts.Count)
                {
                    throw new UnbalancedTransaction();
                }

                var folio = folioAmounts[folioIndex];
                if (folio.Amount > remaining)
                {
                    rows.Add(NewRow(context, entryType, post.AccountId, folio.AccountId, remaining * context.Rate, null, null));
                    folioAmounts[folioIndex] = (folio.AccountId, folio.Amount - remaining);
                    remaining = 0;
                }
                else
                {
                    rows.Add(NewRow(context, entryType, post.AccountId, folio.AccountId, folio.Amount * context.Rate, null, null));
                    remaining -= folio.Amount;
                    folioIndex++;
                }
            }
        }
    }

    internal static string ComputeHash(AccountingOptions options, Ledger row, bool hasPrevious, string? previousHash)
    {
        var payload = HashPayload(options, row, hasPrevious, previousHash);
        var bytes = Encoding.UTF8.GetBytes(payload);
        return Convert.ToHexString(CryptographicOperations.HashData(options.HashingAlgorithm, bytes)).ToLowerInvariant();
    }

    internal static string HashPayload(AccountingOptions options, Ledger row, bool hasPrevious, string? previousHash)
    {
        options.EnsureHashingConfigured();
        var previous = hasPrevious ? previousHash ?? "" : options.HashSeed!;
        var payload = string.Concat(
            row.EntityId.ToString(CultureInfo.InvariantCulture),
            row.TransactionId.ToString(CultureInfo.InvariantCulture),
            row.CurrencyId.ToString(CultureInfo.InvariantCulture),
            row.VatId?.ToString(CultureInfo.InvariantCulture),
            row.PostAccountId.ToString(CultureInfo.InvariantCulture),
            row.FolioAccountId.ToString(CultureInfo.InvariantCulture),
            row.LineItemId?.ToString(CultureInfo.InvariantCulture),
            ModelConfiguration.FormatTimestamp(row.PostingDate),
            row.EntryType == EntryType.Debit ? "D" : "C",
            FloatText.Float(FloatText.ToDouble(row.Amount)),
            ModelConfiguration.FormatTimestamp(row.CreatedAt),
            previous);
        return Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(payload));
    }

    internal static async Task<(bool Found, string? Hash)> PreviousAsync(AccountingDbContext db, long id, Dictionary<long, Ledger> batch, CancellationToken ct)
    {
        var previousId = id - 1;
        if (batch.TryGetValue(previousId, out var inBatch))
        {
            return (db.CurrentEntityId is null || inBatch.EntityId == db.CurrentEntityId, inBatch.Hash);
        }

        var stored = await db.Ledgers.AsNoTracking()
            .Where(x => x.Id == previousId)
            .Select(x => new { x.Hash })
            .FirstOrDefaultAsync(ct);
        return (stored is not null, stored?.Hash);
    }

    internal static async Task HashPendingAsync(AccountingDbContext db, CancellationToken ct)
    {
        if (db.PendingLedgerHashes.Count == 0)
        {
            return;
        }

        var pending = db.PendingLedgerHashes.Where(l => l.Id > 0).OrderBy(l => l.Id).ToList();
        db.PendingLedgerHashes.Clear();
        if (pending.Count == 0)
        {
            return;
        }

        db.AccountingOptions.EnsureHashingConfigured();
        var hashed = new Dictionary<long, Ledger>();
        foreach (var row in pending)
        {
            var previous = await PreviousAsync(db, row.Id, hashed, ct);
            row.Hash = ComputeHash(db.AccountingOptions, row, previous.Found, previous.Hash);
            hashed[row.Id] = row;
        }
    }

    internal static async Task<bool> HasIntegrityAsync(AccountingDbContext db, long transactionId, CancellationToken ct)
    {
        db.AccountingOptions.EnsureHashingConfigured();
        // Read from the database, not the change tracker: a row changed outside the context must not match its tracked copy
        var rows = await db.Unscoped<Ledger>().AsNoTracking()
            .Where(l => l.TransactionId == transactionId && l.DeletedAt == null)
            .OrderBy(l => l.Id)
            .ToListAsync(ct);

        foreach (var row in rows)
        {
            var previous = await PreviousAsync(db, row.Id, new Dictionary<long, Ledger>(), ct);
            var expected = ComputeHash(db.AccountingOptions, row, previous.Found, previous.Hash);
            if (!string.Equals(expected, row.Hash, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
