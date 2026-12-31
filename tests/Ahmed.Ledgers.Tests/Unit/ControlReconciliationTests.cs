using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class ControlReconciliationTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<Party> PartyAsync(Harness h, string code)
    {
        var party = new Party { Code = code, Name = "Party " + code, Kind = PartyKind.Organisation, EntityId = h.Entity.Id };
        h.Db.Parties.Add(party);
        await h.Db.SaveChangesAsync();
        return party;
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

    private static Entry Receipt(Account receivable, Account bank, decimal amount, Party party, DateTime date)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = receivable.Id;
        receipt.EntryDate = date;
        receipt.Narration = "Receipt";
        receipt.PartyId = party.Id;
        receipt.AddLine(Harness.Line(bank, amount));
        return receipt;
    }

    private sealed record Ledger(Account Receivable, Account Payable);

    private static async Task<Ledger> SetUpAsync(Harness h)
    {
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var payable = await h.AccountAsync(AccountType.Payable, "Creditors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var a = await PartyAsync(h, "A");
        var b = await PartyAsync(h, "B");

        h.Db.Balances.Add(new Balance
        {
            AccountId = receivable.Id,
            BalanceType = Side.Debit,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            PeriodId = h.Period.Id,
            CurrencyId = h.Currency.Id,
            EntryDate = new DateTime(Year, 1, 1),
            BalanceValue = 300m,
        });
        await h.Db.SaveChangesAsync();

        var invoiceA = Invoice(receivable, revenue, 1000m, a, new DateTime(Year, 1, 10));
        var invoiceB = Invoice(receivable, revenue, 400m, b, new DateTime(Year, 1, 11));
        var partyless = Invoice(receivable, revenue, 250m, null, new DateTime(Year, 1, 12));
        var receiptA = Receipt(receivable, bank, 600m, a, new DateTime(Year, 1, 20));
        foreach (var entry in new[] { invoiceA, invoiceB, partyless, receiptA })
        {
            await h.Db.PostAsync(entry);
        }

        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = new DateTime(Year, 1, 20),
            EntryId = receiptA.Id,
            TargetId = invoiceA.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 600m,
        });
        await h.Db.SaveChangesAsync();

        return new Ledger(receivable, payable);
    }

    [Fact]
    public async Task ControlBalanceIsThePartyTotalPlusTheOpeningAndPartylessPostings()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var rows = await ControlReconciliation.GetAsync(h.Db, h.Entity, new DateTime(Year, 12, 31));

        var row = Assert.Single(rows);
        Assert.Equal(l.Receivable.Id, row.Account.Id);
        Assert.Equal(1350m, row.ControlBalance);
        Assert.Equal(800m, row.PartyTotal);
        Assert.Equal(300m, row.OpeningBalance);
        Assert.Equal(250m, row.PartylessPostings);
        Assert.Equal(550m, row.Difference);
        Assert.Equal(row.ControlBalance, row.PartyTotal + row.OpeningBalance + row.PartylessPostings);
    }
}
