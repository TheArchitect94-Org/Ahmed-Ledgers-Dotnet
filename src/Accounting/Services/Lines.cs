using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;
using Accounting.Entries;

namespace Accounting.Services;

public static class Lines
{
    /// <summary>Adds a line to an entry after checking it.</summary>
    public static async Task<bool> AddLineAsync(this AccountingDbContext db, Entry entry, EntryLine item, CancellationToken ct = default)
    {
        var options = db.AccountingOptions;
        var account = item.Account is { } loaded && loaded.Id == item.AccountId && item.AccountId != 0
            ? loaded
            : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == item.AccountId, ct)
              ?? throw new MissingAccount(Rules.TypeLabel(options, entry.EntryKind) + " Line");

        Rules.CheckLine(options, entry.EntryKind, account);
        Rules.CheckTax(options, entry.EntryKind, item);

        var currencyId = entry.CurrencyId;
        if (currencyId == 0 && entry.AccountId != 0)
        {
            var mainAccount = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == entry.AccountId, ct);
            currencyId = mainAccount?.CurrencyId ?? 0;
        }

        if (options.SingleCurrency.Contains(account.AccountType) && currencyId != 0 && account.CurrencyId != currencyId)
        {
            throw new InvalidCurrency("Entry", Labels.Account(options, account, true));
        }

        if (entry.Id != 0 && await db.IsPostedAsync(entry.Id, ct))
        {
            throw new PostedEntry("add EntryLine to");
        }

        if (item.AccountId == entry.AccountId)
        {
            throw new RedundantEntry();
        }

        return entry.AddLine(item);
    }

    /// <summary>Removes a line from an entry.</summary>
    public static async Task RemoveLineAsync(this AccountingDbContext db, Entry entry, EntryLine entryLine, CancellationToken ct = default)
    {
        if (entryLine.Id != 0 && await db.Postings.AnyAsync(l => l.LineId == entryLine.Id, ct))
        {
            throw new PostedEntry("remove Lines from");
        }

        entry.RemoveLine(entryLine);
    }

    /// <summary>Stages the removal of a tax from a line.</summary>
    public static async Task RemoveTaxAsync(this AccountingDbContext db, EntryLine entryLine, Tax tax, CancellationToken ct = default)
    {
        if (entryLine.Id != 0 && await db.Postings.AnyAsync(l => l.LineId == entryLine.Id, ct))
        {
            throw new PostedEntry("remove Tax from");
        }

        entryLine.RemoveTax(tax);
    }

    /// <summary>Adds a tax to a line.</summary>
    public static async Task<bool> AddTaxAsync(this AccountingDbContext db, EntryLine entryLine, Tax tax, CancellationToken ct = default)
    {
        if (entryLine.Id != 0 && await db.Postings.AnyAsync(l => l.LineId == entryLine.Id, ct))
        {
            throw new PostedEntry("add Tax to");
        }

        return entryLine.AddTax(tax);
    }
}
