using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class PartyRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Party;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessPartyAsync(db, (Party)entry.Entity, ct);

    private static async Task ProcessPartyAsync(LedgerDbContext db, Party party, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(party.Code))
        {
            throw new InvalidParty("code is required");
        }

        if (string.IsNullOrWhiteSpace(party.Name))
        {
            throw new InvalidParty("name is required");
        }

        if (party.Kind == PartyKind.Undefined)
        {
            throw new MissingPartyKind();
        }

        await EnsureUniquePartyCodeAsync(db, party, ct);
    }

    private static async Task EnsureUniquePartyCodeAsync(LedgerDbContext db, Party party, CancellationToken ct)
    {
        var live = db.ChangeTracker.Entries<Party>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged)
            .Select(e => e.Entity)
            .Where(p => !ReferenceEquals(p, party) && p.EntityId == party.EntityId && p.DeletedAt == null)
            .ToList();
        if (live.Any(p => string.Equals(p.Code, party.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicatePartyCode(party.Code);
        }

        var trackedIds = db.ChangeTracker.Entries<Party>().Select(e => e.Entity.Id).ToHashSet();
        var stored = await db.Unscoped<Party>()
            .Where(p => p.EntityId == party.EntityId && p.Id != party.Id)
            .Select(p => new { p.Id, p.Code })
            .ToListAsync(ct);
        if (stored.Any(p => !trackedIds.Contains(p.Id) && string.Equals(p.Code, party.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicatePartyCode(party.Code);
        }
    }

    internal static async Task<Party?> CheckEntryPartyAsync(LedgerDbContext db, Entry entry, Account account, bool checkUse, bool checkRequired,
        CancellationToken ct)
    {
        var options = db.LedgerOptions;
        var party = entry.Party is { Id: 0 } navigated
            ? navigated
            : entry.PartyId is { } id
                ? await db.Parties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == id, ct)
                  ?? throw new InvalidParty("does not exist")
                : null;

        if (party is null)
        {
            if (checkRequired && await RequiresPartyAsync(db, entry, account, ct))
            {
                throw new PartyRequired(Labels.Account(options, account, true));
            }

            return null;
        }

        if (checkUse)
        {
            var label = Labels.Party(party);
            if (party.EntityId != entry.EntityId)
            {
                throw new InvalidParty(label + " must belong to the same Entity");
            }

            if (party.DeletedAt is not null)
            {
                throw new InvalidParty(label + " is deleted");
            }

            if (!party.IsActive)
            {
                throw new InvalidParty(label + " is inactive");
            }

            if (party.Kind == PartyKind.Undefined)
            {
                throw new MissingPartyKind();
            }
        }

        return party;
    }

    private static async Task<bool> RequiresPartyAsync(LedgerDbContext db, Entry entry, Account account, CancellationToken ct)
    {
        var required = db.LedgerOptions.PartyRequiredFor;
        if (required.Contains(account.AccountType))
        {
            return true;
        }

        if (entry.Id == 0)
        {
            return false;
        }

        var lineAccounts = await (from l in db.Unscoped<EntryLine>()
                                  join a in db.Accounts.IgnoreQueryFilters() on l.AccountId equals a.Id
                                  where l.EntryId == entry.Id
                                  select a)
            .ToListAsync(ct);
        return lineAccounts.Any(a => required.Contains(a.AccountType));
    }
}
