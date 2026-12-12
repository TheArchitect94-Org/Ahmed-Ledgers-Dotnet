using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class LineRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is EntryLine;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessLineAsync(db, entry, (EntryLine)entry.Entity, ct);


    private static async Task ProcessLineAsync(AccountingDbContext db, EntityEntry tracked, EntryLine entryLine, CancellationToken ct)
    {
        if (entryLine.Amount < 0)
        {
            throw new NegativeAmount("EntryLine");
        }

        if (entryLine.Quantity < 0)
        {
            throw new NegativeQuantity();
        }

        if (tracked.State == EntityState.Modified && entryLine.EntryId is { } entryId
            && HasChangedValues(tracked) && await db.IsPostedAsync(entryId, ct))
        {
            throw new PostedEntry("change an EntryLine of");
        }

        if (entryLine.HasStagedTaxChanges && entryLine.Id != 0 && await db.Postings.AnyAsync(l => l.LineId == entryLine.Id, ct))
        {
            throw new PostedEntry(entryLine.StagedAdditions.Count > 0 ? "add Tax to" : "remove Tax from");
        }

        var checkCostCentre = tracked.State == EntityState.Added
            || tracked.Property(nameof(EntryLine.AccountId)).IsModified
            || tracked.Property(nameof(EntryLine.CostCentreId)).IsModified;
        if (checkCostCentre)
        {
            var lineAccount = entryLine.Account is { } loaded && loaded.Id == entryLine.AccountId
                ? loaded
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == entryLine.AccountId, ct)
                  ?? throw new MissingAccount(Entries.Rules.TypeLabel(db.AccountingOptions, EntryKind.Journal) + " Line");
            if (entryLine.CostCentre is { Id: not 0 } navigatedCostCentre)
            {
                entryLine.CostCentreId = navigatedCostCentre.Id;
            }

            entryLine.CostCentre = await CostCentreRule.CheckCostCentreUseAsync(db, lineAccount, entryLine.EntityId, entryLine.CostCentreId,
                entryLine.CostCentre, true, ct);
        }

        await TaxRule.SyncTaxesAsync(db, entryLine, ct);
    }

    private static bool HasChangedValues(EntityEntry tracked) =>
        tracked.Properties.Any(p => p.IsModified && p.Metadata.Name is not ("UpdatedAt" or "CreatedAt"));

    internal static async Task FlushLinesAsync(AccountingDbContext db, Entry entry, CancellationToken ct)
    {
        if (entry.StagedLines.Count == 0)
        {
            return;
        }

        var options = db.AccountingOptions;
        var posted = entry.Id != 0 && await db.IsPostedAsync(entry.Id, ct);

        foreach (var item in entry.StagedLines.ToList())
        {
            var lineAccount = item.Account is { } loaded && loaded.Id == item.AccountId
                ? loaded
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == item.AccountId, ct)
                  ?? throw new MissingAccount(Entries.Rules.TypeLabel(db.AccountingOptions, entry.EntryKind) + " Line");

            if (await AccountRule.HasChildrenAsync(db, lineAccount.Id, ct))
            {
                throw new GroupAccount(Labels.Account(options, lineAccount, true));
            }

            if (options.SingleCurrency.Contains(lineAccount.AccountType) && lineAccount.CurrencyId != entry.CurrencyId)
            {
                throw new InvalidCurrency("Entry", Labels.Account(db.AccountingOptions, lineAccount, true));
            }

            if (posted)
            {
                throw new PostedEntry("add EntryLine to");
            }

            if (item.AccountId == entry.AccountId)
            {
                throw new RedundantEntry();
            }

            Entries.Rules.CheckLine(options, entry.EntryKind, lineAccount);
            item.Account = lineAccount;
            item.AccountId = lineAccount.Id;

            // A line belongs to its entry's entity, as the entry does
            if (item.EntityId == 0)
            {
                item.EntityId = entry.EntityId != 0 ? entry.EntityId : db.ResolveEntityId(0);
            }

            await TaxRule.SyncTaxesAsync(db, item, ct);
            Entries.Rules.CheckTax(options, entry.EntryKind, item);

            if (db.Entry(item).State == EntityState.Detached)
            {
                if (item.Id == 0)
                {
                    db.Lines.Add(item);
                }
                else
                {
                    db.Lines.Update(item);
                }
            }
        }

        entry.MoveStagedLinesToNavigation();
    }
}
