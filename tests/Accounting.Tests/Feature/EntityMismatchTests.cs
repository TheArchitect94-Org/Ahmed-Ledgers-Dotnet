using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/EntityMismatchTest.php. The upstream data provider is a list of names, each run through
/// <see cref="Call"/>. Constructors and methods that take an entity are asked for it, and the upstream "logged in" user
/// is the harness user, held by the context.
/// </summary>
public class EntityMismatchTests
{
    /// <summary>The calls of the upstream data provider that take an entity.</summary>
    public static IEnumerable<object[]> EntityCalls() =>
    [
        ["balance sheet"],
        ["income statement"],
        ["cash flow statement"],
        ["trial balance"],
        ["aging schedule"],
        ["section balances"],
        ["opening balances"],
        ["monthly results"],
        ["reporting period"],
    ];

    /// <summary>Makes the call of the named statement, for the entity, on the context.</summary>
    private static async Task Call(string name, AccountingDbContext db, Entity entity)
    {
        switch (name)
        {
            case "balance sheet":
                await new BalanceSheet(db, entity).GetSectionsAsync();
                break;
            case "income statement":
                await new IncomeStatement(db, entity).GetSectionsAsync();
                break;
            case "cash flow statement":
                await new CashFlowStatement(db, entity).GetSectionsAsync();
                break;
            case "trial balance":
                await new TrialBalance(db, entity).GetSectionsAsync();
                break;
            case "aging schedule":
                await new AgingSchedule(db, entity, AccountType.Receivable).GetSectionsAsync();
                break;
            case "section balances":
                await db.SectionBalancesAsync(entity, [AccountType.Bank]);
                break;
            case "opening balances":
                await db.OpeningBalancesAsync(entity, DateTime.Now.Year);
                break;
            case "monthly results":
                await IncomeStatement.GetResultsAsync(db, entity, DateTime.Now.Month, DateTime.Now.Year);
                break;
            case "reporting period":
                await db.GetPeriodAsync(DateTime.Now, entity);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    /// <summary>Another entity with a currency and a current reporting period, set up with nobody logged in.</summary>
    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = other.Id };
        anonymous.Currencies.Add(currency);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = currency.Id;
        await anonymous.SaveChangesAsync();

        anonymous.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = other.Id });
        await anonymous.SaveChangesAsync();
        return other;
    }

    [Theory]
    [MemberData(nameof(EntityCalls))]
    public async Task OtherEntity(string name)
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        // Asking for another entity fails rather than coming back empty
        await Assert.ThrowsAsync<EntityMismatch>(() => Call(name, h.Db, other));
    }

    [Theory]
    [MemberData(nameof(EntityCalls))]
    public async Task OwnEntity(string name)
    {
        await using var h = await Harness.CreateAsync();

        await Call(name, h.Db, h.Entity);
    }

    [Theory]
    [MemberData(nameof(EntityCalls))]
    public async Task NobodyLoggedIn(string name)
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        // Any entity can be asked for with nobody logged in, as on the console
        await using var anonymous = h.AnonymousDb();
        await Call(name, anonymous, other);
    }
}
