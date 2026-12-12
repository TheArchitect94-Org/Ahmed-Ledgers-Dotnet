using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class PartyTests
{
    private static async Task<Party> PartyAsync(Harness h, string code, string? name = null, bool active = true, PartyKind? kind = null)
    {
        var party = new Party
        {
            Code = code,
            Name = name ?? "Party " + code,
            IsActive = active,
            Kind = kind ?? PartyKind.Person,
            EntityId = h.Entity.Id,
        };
        h.Db.Parties.Add(party);
        await h.Db.SaveChangesAsync();
        return party;
    }

    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();
        return other;
    }

    private static Entry Invoice(Account receivable, Account revenue, decimal amount, Party? party, DateTime date)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = date;
        invoice.Narration = "Invoice";
        invoice.PartyId = party?.Id;
        invoice.AddLine(Harness.Line(revenue, amount));
        return invoice;
    }

    private static Entry Receipt(Account receivable, Account bank, decimal amount, Party? party, DateTime date)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = receivable.Id;
        receipt.EntryDate = date;
        receipt.Narration = "Receipt";
        receipt.PartyId = party?.Id;
        receipt.AddLine(Harness.Line(bank, amount));
        return receipt;
    }

    [Fact]
    public async Task CreatesAPartyInTheEntity()
    {
        await using var h = await Harness.CreateAsync();

        var party = await PartyAsync(h, "P1", "Acme Ltd", kind: PartyKind.Organisation);

        var stored = await h.Db.Parties.AsNoTracking().SingleAsync(p => p.Id == party.Id);
        Assert.Equal("P1", stored.Code);
        Assert.Equal("Acme Ltd", stored.Name);
        Assert.Equal(PartyKind.Organisation, stored.Kind);
        Assert.True(stored.IsActive);
        Assert.Equal(h.Entity.Id, stored.EntityId);
        Assert.Null(stored.TaxNumber);
    }

    [Fact]
    public async Task PartyWithoutAKindIsRefused()
    {
        await using var h = await Harness.CreateAsync();

        var error = await Assert.ThrowsAsync<MissingPartyKind>(() => PartyAsync(h, "P1", kind: (PartyKind)0));
        Assert.Equal("A Party must have a Kind", error.Message);
    }

    [Fact]
    public async Task EntryWhosePartyHasNoKindIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var party = await PartyAsync(h, "P1", "Acme");
        await h.Db.Parties.Where(p => p.Id == party.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Kind, (PartyKind)0));
        h.Db.ChangeTracker.Clear();

        var error = await Assert.ThrowsAsync<MissingPartyKind>(() => h.Db.PostAsync(Invoice(receivable, revenue, 100, party, DateTime.Now)));
        Assert.Equal("A Party must have a Kind", error.Message);
    }

    [Fact]
    public async Task DuplicateCodeIsRefusedIgnoringCase()
    {
        await using var h = await Harness.CreateAsync();
        await PartyAsync(h, "P1");

        var error = await Assert.ThrowsAsync<DuplicatePartyCode>(() => PartyAsync(h, "p1"));
        Assert.Equal("A Party with the code p1 already exists", error.Message);
    }

    [Fact]
    public async Task PartyFromAnotherEntityIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);
        await using var anonymous = h.AnonymousDb();
        var foreign = new Party { Code = "FOREIGN", Name = "Foreign", Kind = PartyKind.Person, EntityId = other.Id };
        anonymous.Parties.Add(foreign);
        await anonymous.SaveChangesAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        var error = await Assert.ThrowsAsync<InvalidParty>(() => h.Db.PostAsync(Invoice(receivable, revenue, 100, foreign, DateTime.Now)));
        Assert.Equal("Party " + Labels.Party(foreign) + " must belong to the same Entity", error.Message);
    }

    [Fact]
    public async Task RequiredPartyOnAConfiguredMainAccountIsRefused()
    {
        await using var h = await Harness.CreateAsync(o => o.PartyRequiredFor = [AccountType.Receivable]);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        var error = await Assert.ThrowsAsync<PartyRequired>(() => h.Db.PostAsync(Invoice(receivable, revenue, 100, null, DateTime.Now)));
        Assert.Equal("A Party is required for " + Labels.Account(h.Options, receivable, true), error.Message);
    }

    [Fact]
    public async Task RequiredPartyOnAConfiguredLineAccountIsRefused()
    {
        await using var h = await Harness.CreateAsync(o => o.PartyRequiredFor = [AccountType.OperatingRevenue]);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        var error = await Assert.ThrowsAsync<PartyRequired>(() => h.Db.PostAsync(Invoice(receivable, revenue, 100, null, DateTime.Now)));
        Assert.Equal("A Party is required for " + Labels.Account(h.Options, revenue, true), error.Message);
    }

    [Fact]
    public async Task InactivePartyIsRefusedOnANewEntryAndOldEntriesStillVerify()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var party = await PartyAsync(h, "P1", "Acme");
        var invoice = Invoice(receivable, revenue, 100, party, DateTime.Now);
        await h.Db.PostAsync(invoice);

        party.IsActive = false;
        await h.Db.SaveChangesAsync();

        Assert.True(await h.Db.HasIntegrityAsync(invoice.Id));
        var stored = await h.Db.Entries.AsNoTracking().SingleAsync(e => e.Id == invoice.Id);
        Assert.Equal(party.Id, stored.PartyId);

        var error = await Assert.ThrowsAsync<InvalidParty>(() => h.Db.PostAsync(Invoice(receivable, revenue, 50, party, DateTime.Now)));
        Assert.Equal("Party " + Labels.Party(party) + " is inactive", error.Message);
    }

    [Fact]
    public async Task PartyIsCopiedOntoEveryPostingRowOfTheEntry()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var party = await PartyAsync(h, "P1", "Acme");
        var invoice = Invoice(receivable, revenue, 100, party, DateTime.Now);
        await h.Db.PostAsync(invoice);

        var rows = await h.Db.Postings.AsNoTracking().Where(p => p.EntryId == invoice.Id).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(party.Id, row.PartyId));
    }

    [Fact]
    public async Task SoftDeleteOfAUsedPartyIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var party = await PartyAsync(h, "P1", "Acme");
        await h.Db.PostAsync(Invoice(receivable, revenue, 100, party, DateTime.Now));

        h.Db.Parties.Remove(party);
        var error = await Assert.ThrowsAsync<PartyInUse>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Party " + Labels.Party(party) + " cannot be deleted because postings use it", error.Message);
    }

    private static Settlement SettlementOf(Harness h, Entry receipt, Entry invoice, decimal amount) => new()
    {
        EntityId = h.Entity.Id,
        SettlementDate = DateTime.Now,
        EntryId = receipt.Id,
        TargetId = invoice.Id,
        TargetType = SettlementTarget.Entry,
        Amount = amount,
    };

    [Fact]
    public async Task SettlementWithTheSamePartyIsAllowed()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var acme = await PartyAsync(h, "P1", "Acme");
        var invoice = Invoice(receivable, revenue, 100, acme, DateTime.Now);
        await h.Db.PostAsync(invoice);
        var receipt = Receipt(receivable, bank, 40, acme, DateTime.Now);
        await h.Db.PostAsync(receipt);

        h.Db.Settlements.Add(SettlementOf(h, receipt, invoice, 40));
        await h.Db.SaveChangesAsync();

        Assert.Single(await h.Db.Settlements.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task SettlementOfAPartylessInvoiceByAPartyTaggedReceiptIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var acme = await PartyAsync(h, "P1", "Acme");
        var invoice = Invoice(receivable, revenue, 100, null, DateTime.Now);
        await h.Db.PostAsync(invoice);
        var receipt = Receipt(receivable, bank, 40, acme, DateTime.Now);
        await h.Db.PostAsync(receipt);

        h.Db.Settlements.Add(SettlementOf(h, receipt, invoice, 40));

        await Assert.ThrowsAsync<InvalidSettlementParty>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task SettlementOfPartylessEntriesIsAllowed()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var invoice = Invoice(receivable, revenue, 100, null, DateTime.Now);
        await h.Db.PostAsync(invoice);
        var receipt = Receipt(receivable, bank, 40, null, DateTime.Now);
        await h.Db.PostAsync(receipt);

        h.Db.Settlements.Add(SettlementOf(h, receipt, invoice, 40));
        await h.Db.SaveChangesAsync();

        Assert.Single(await h.Db.Settlements.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task SettlementAcrossTwoPartiesIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var first = await PartyAsync(h, "P1", "Acme");
        var second = await PartyAsync(h, "P2", "Beta");
        var invoice = Invoice(receivable, revenue, 100, first, DateTime.Now);
        await h.Db.PostAsync(invoice);
        var receipt = Receipt(receivable, bank, 40, second, DateTime.Now);
        await h.Db.PostAsync(receipt);

        h.Db.Settlements.Add(SettlementOf(h, receipt, invoice, 40));

        await Assert.ThrowsAsync<InvalidSettlementParty>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task StatementAndBalancesMatchTheHandComputedFigures()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var year = DateTime.Now.Year;
        var march = new DateTime(year, 3, 10);
        var april = new DateTime(year, 4, 10);
        var may = new DateTime(year, 5, 10);
        var acme = await PartyAsync(h, "P1", "Acme");
        var beta = await PartyAsync(h, "P2", "Beta");
        var unused = await PartyAsync(h, "P3", "Unused");

        var invoiceA = Invoice(receivable, revenue, 100, acme, march);
        await h.Db.PostAsync(invoiceA);
        var invoiceB = Invoice(receivable, revenue, 50, acme, april);
        await h.Db.PostAsync(invoiceB);
        await h.Db.PostAsync(Invoice(receivable, revenue, 30, beta, april));
        await h.Db.PostAsync(Receipt(receivable, bank, 40, acme, may));

        var statement = await PartyReport.StatementAsync(h.Db, acme, april, may, CancellationToken.None, receivable);

        Assert.Equal(100m, statement.OpeningBalance);
        Assert.Equal(110m, statement.ClosingBalance);
        Assert.Equal(2, statement.Rows.Count);
        Assert.Equal(new DateTime(year, 4, 10), statement.Rows[0].PostingDate.Date);
        Assert.Equal(invoiceB.Number, statement.Rows[0].EntryNumber);
        Assert.Equal(receivable.Name, statement.Rows[0].AccountName);
        Assert.Equal(50m, statement.Rows[0].Debit);
        Assert.Equal(0m, statement.Rows[0].Credit);
        Assert.Equal(150m, statement.Rows[0].RunningBalance);
        Assert.Equal(0m, statement.Rows[1].Debit);
        Assert.Equal(40m, statement.Rows[1].Credit);
        Assert.Equal(110m, statement.Rows[1].RunningBalance);

        var balances = await PartyReport.BalancesAsync(h.Db, h.Entity, may, CancellationToken.None);

        Assert.Equal(5, balances.Count);
        Assert.Equal((acme.Id, bank.Id, 40m), (balances[0].Party.Id, balances[0].Account.Id, balances[0].Balance));
        Assert.Equal((acme.Id, receivable.Id, 110m), (balances[1].Party.Id, balances[1].Account.Id, balances[1].Balance));
        Assert.Equal((acme.Id, revenue.Id, -150m), (balances[2].Party.Id, balances[2].Account.Id, balances[2].Balance));
        Assert.Equal((beta.Id, receivable.Id, 30m), (balances[3].Party.Id, balances[3].Account.Id, balances[3].Balance));
        Assert.Equal((beta.Id, revenue.Id, -30m), (balances[4].Party.Id, balances[4].Account.Id, balances[4].Balance));
        Assert.DoesNotContain(balances, b => b.Party.Id == unused.Id);
    }

    [Fact]
    public async Task StatementWithoutAnAccountCoversEveryPostingAndTotalsToZero()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var year = DateTime.Now.Year;
        var acme = await PartyAsync(h, "P1", "Acme");
        await h.Db.PostAsync(Invoice(receivable, revenue, 100, acme, new DateTime(year, 3, 10)));
        await h.Db.PostAsync(Receipt(receivable, bank, 40, acme, new DateTime(year, 5, 10)));

        var statement = await PartyReport.StatementAsync(h.Db, acme, new DateTime(year, 4, 1), new DateTime(year, 5, 31),
            CancellationToken.None);

        Assert.Equal(0m, statement.OpeningBalance);
        Assert.Equal(0m, statement.ClosingBalance);
        Assert.Equal(2, statement.Rows.Count);
        Assert.Equal(new[] { "Cash", "Debtors" }, statement.Rows.Select(r => r.AccountName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(40m, statement.Rows.Sum(r => r.Debit));
        Assert.Equal(40m, statement.Rows.Sum(r => r.Credit));
        Assert.Equal(0m, statement.Rows[^1].RunningBalance);
    }
}
