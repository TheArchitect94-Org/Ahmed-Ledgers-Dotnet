using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class GroupStatementsTests
{
    private static async Task JournalAsync(LedgerDbContext db, Entity entity, Account main, Account line, decimal amount, DateTime date)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = main.Id;
        journal.EntityId = entity.Id;
        journal.CurrencyId = entity.CurrencyId!.Value;
        journal.ExchangeRateId = (await db.GetDefaultRateAsync(entity)).Id;
        journal.EntryDate = date;
        journal.Narration = "Journal";
        journal.Credited = false;
        journal.AddLine(Harness.Line(line, amount));
        await db.PostAsync(journal);
    }

    private static async Task<Entity> DaughterAsync(LedgerDbContext db, Entity parent, string currencyCode, int year, bool withPeriod)
    {
        var daughter = new Entity { Name = "Daughter " + currencyCode, ParentId = parent.Id };
        db.Entities.Add(daughter);
        await db.SaveChangesAsync();

        var currency = new Currency { Name = currencyCode + " currency", CurrencyCode = currencyCode, EntityId = daughter.Id };
        db.Currencies.Add(currency);
        await db.SaveChangesAsync();
        daughter.CurrencyId = currency.Id;
        await db.SaveChangesAsync();

        if (withPeriod)
        {
            db.Periods.Add(new Period { CalendarYear = year, PeriodCount = 1, EntityId = daughter.Id });
            await db.SaveChangesAsync();
        }

        return daughter;
    }

    private static async Task<Account> DaughterAccountAsync(LedgerDbContext db, Entity daughter, AccountType type, string name)
    {
        var account = new Account { Name = name, AccountType = type, CurrencyId = daughter.CurrencyId!.Value, EntityId = daughter.Id };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account;
    }

    [Fact]
    public async Task SumsTheParentAndADaughterInTheSameCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var year = h.Period.CalendarYear;
        var bank = await h.AccountAsync(AccountType.Bank, "Parent bank");
        var capital = await h.AccountAsync(AccountType.Equity, "Parent capital");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Parent sales");
        await JournalAsync(h.Db, h.Entity, bank, capital, 1000m, new DateTime(year, 1, 2));
        await JournalAsync(h.Db, h.Entity, bank, sales, 300m, new DateTime(year, 3, 3));

        await using var db = h.AnonymousDb();
        var daughter = await DaughterAsync(db, h.Entity, "GBP", year, withPeriod: true);
        var daughterBank = await DaughterAccountAsync(db, daughter, AccountType.Bank, "Daughter bank");
        var daughterCapital = await DaughterAccountAsync(db, daughter, AccountType.Equity, "Daughter capital");
        var daughterExpense = await DaughterAccountAsync(db, daughter, AccountType.OperatingExpense, "Daughter expense");
        await JournalAsync(db, daughter, daughterBank, daughterCapital, 500m, new DateTime(year, 1, 2));
        await JournalAsync(db, daughter, daughterExpense, daughterBank, 120m, new DateTime(year, 2, 5));

        var end = new DateTime(year, 12, 31);
        var sheet = await GroupStatements.BalanceSheetAsync(db, h.Entity, end);

        Assert.Equal(1680m, sheet.Totals["ASSETS"]);
        Assert.Equal(-1500m, sheet.Totals["EQUITY"]);
        Assert.Equal(1680m, sheet.Totals["TOTAL_EQUITY"]);
        Assert.Equal(1680m, sheet.Totals["NET_ASSETS"]);
        Assert.Equal(
            new (string Name, decimal Amount)[] { ("Test Entity", 1300m), (daughter.Name, 380m) },
            sheet.Members.Select(m => (m.Entity.Name, m.Amount)).ToArray());

        var income = await GroupStatements.IncomeStatementAsync(db, h.Entity, new DateTime(year, 1, 1), end);

        Assert.Equal(-300m, income.Totals["OPERATING_REVENUES"]);
        Assert.Equal(120m, income.Totals["OPERATING_EXPENSES"]);
        Assert.Equal(180m, income.Totals["GROSS_PROFIT"]);
        Assert.Equal(180m, income.Totals["NET_PROFIT"]);
        Assert.Equal(
            new (string Name, decimal Amount)[] { ("Test Entity", 300m), (daughter.Name, -120m) },
            income.Members.Select(m => (m.Entity.Name, m.Amount)).ToArray());
    }

    [Fact]
    public async Task RefusesEntitiesInDifferentCurrencies()
    {
        await using var h = await Harness.CreateAsync();
        var year = h.Period.CalendarYear;

        await using var db = h.AnonymousDb();
        await DaughterAsync(db, h.Entity, "USD", year, withPeriod: false);

        var end = new DateTime(year, 12, 31);
        var sheet = await Assert.ThrowsAsync<MixedGroupCurrencies>(() => GroupStatements.BalanceSheetAsync(db, h.Entity, end));
        Assert.Contains("Test Entity (GBP), Daughter USD (USD)", sheet.Message);

        await Assert.ThrowsAsync<MixedGroupCurrencies>(() =>
            GroupStatements.IncomeStatementAsync(db, h.Entity, new DateTime(year, 1, 1), end));
    }

    [Fact]
    public async Task RequiresNoSignedInEntityWhenDaughtersAreIncluded()
    {
        await using var h = await Harness.CreateAsync();
        var year = h.Period.CalendarYear;

        await using (var anonymous = h.AnonymousDb())
        {
            await DaughterAsync(anonymous, h.Entity, "GBP", year, withPeriod: true);
        }

        await Assert.ThrowsAsync<EntityMismatch>(() => GroupStatements.BalanceSheetAsync(h.Db, h.Entity, new DateTime(year, 12, 31)));
    }
}
