using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class TaxRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Tax;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessTaxAsync(db, (Tax)entry.Entity, ct);


    private static async Task ProcessTaxAsync(LedgerDbContext db, Tax tax, CancellationToken ct)
    {
        tax.Rate = Math.Abs(tax.Rate);
        if (tax.Rate == 0)
        {
            tax.AccountId = null;
            tax.Account = null;
            return;
        }

        if (tax.AccountId is null)
        {
            throw new MissingTaxAccount(tax.Rate);
        }

        var account = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == tax.AccountId, ct)
            ?? throw new MissingAccount("Tax");
        if (account.AccountType != AccountType.Control)
        {
            throw new InvalidAccountType("Tax", Entries.Rules.Label(db.LedgerOptions, AccountType.Control));
        }
    }

    internal static async Task SyncTaxesAsync(LedgerDbContext db, EntryLine entryLine, CancellationToken ct)
    {
        if (entryLine.Id != 0 && db.Entry(entryLine).State != EntityState.Detached
            && !db.Entry(entryLine).Collection(l => l.AppliedTaxes).IsLoaded)
        {
            await db.AppliedTaxes.Include(a => a.Tax).Where(a => a.LineId == entryLine.Id).ToListAsync(ct);
        }

        var existing = entryLine.AppliedTaxes.ToList();
        foreach (var applied in existing.Where(a => a.Tax is null))
        {
            applied.Tax = await db.Unscoped<Tax>().FirstAsync(v => v.Id == applied.TaxId, ct);
        }

        var removed = entryLine.StagedRemovals;
        foreach (var applied in existing.Where(a => removed.Contains(a.TaxId)))
        {
            entryLine.AppliedTaxes.Remove(applied);
            db.AppliedTaxes.Remove(applied);
        }

        var taxes = existing
            .Where(a => a.Tax is not null && !removed.Contains(a.TaxId))
            .OrderBy(a => a.Id)
            .Select(a => a.Tax!)
            .ToList();
        foreach (var added in entryLine.StagedAdditions)
        {
            if (taxes.All(v => v.Id != added.Id))
            {
                taxes.Add(added);
            }
        }

        foreach (var (tax, amount) in TaxCalculator.Compute(entryLine, taxes))
        {
            var row = entryLine.AppliedTaxes.FirstOrDefault(a => a.TaxId == tax.Id);
            if (row is null)
            {
                entryLine.AppliedTaxes.Add(new AppliedTax { TaxId = tax.Id, Tax = tax, Amount = amount });
            }
            else
            {
                row.Amount = amount;
            }
        }

        entryLine.ClearStagedTaxes();
    }
}
