using Ahmed.Ledgers;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class LabelsTests
{
    private static readonly LedgerOptions Options = new();

    [Fact]
    public void SettlementLabel()
    {
        var settlement = new Settlement
        {
            Entry = Harness.NewEntry(EntryKind.Receipt, e =>
            {
                e.Number = "RC01/0001";
            }),
            SettlementDate = new DateTime(2026, 12, 8),
        };

        Assert.Equal("Settling RC01/0001 on 2026-12-08 00:00:00", Labels.Settlement(settlement));
        Assert.Equal("Settlement: Settling RC01/0001 on 2026-12-08 00:00:00", Labels.Settlement(settlement, withType: true));
    }

    [Fact]
    public void PeriodRateLabel()
    {
        var periodRate = new PeriodRate
        {
            Period = new Period { CalendarYear = 2026 },
            ExchangeRate = new ExchangeRate { Rate = 1.5m, Currency = new Currency { CurrencyCode = "USD" } },
        };

        Assert.Equal("2026 USD at 1.5", Labels.PeriodRate(periodRate));
        Assert.Equal("PeriodRate: 2026 USD at 1.5", Labels.PeriodRate(periodRate, withType: true));
    }

    [Fact]
    public void PeriodRateLabelWritesWholeRatesWithoutDecimals()
    {
        var periodRate = new PeriodRate
        {
            Period = new Period { CalendarYear = 2025 },
            ExchangeRate = new ExchangeRate { Rate = 1.0000m, Currency = new Currency { CurrencyCode = "EUR" } },
        };

        Assert.Equal("2025 EUR at 1", Labels.PeriodRate(periodRate));
    }

    [Fact]
    public void TranslationLabel()
    {
        var translation = new Translation
        {
            Period = new Period { CalendarYear = 2026 },
            Entry = Harness.NewEntry(EntryKind.Invoice, e =>
            {
                e.Number = "IN01/0001";
            }),
        };

        Assert.Equal(
            "2026 Forex Translation Entry IN01/0001 for 100.00",
            Labels.Translation(Options, translation, 100m));
        Assert.Equal(
            "Translation: 2026 Forex Translation Entry IN01/0001 for 100.00",
            Labels.Translation(Options, translation, 100m, withType: true));
    }

    [Fact]
    public void PeriodLabel()
    {
        var period = new Period { CalendarYear = 2026 };

        Assert.Equal("2026", Labels.Period(period));
        Assert.Equal("Period: 2026", Labels.Period(period, withType: true));
    }

    [Fact]
    public void LineLabelUsesNetAmount()
    {
        var account = new Account { Name = "Sales", AccountType = AccountType.OperatingRevenue };
        var entryLine = new EntryLine { Account = account, AccountId = 1, Amount = 50m, Quantity = 2m };

        Assert.Equal("Sales for 100", Labels.EntryLine(Options, entryLine));
        Assert.Equal("EntryLine: Sales for 100", Labels.EntryLine(Options, entryLine, withType: true));
    }

    [Fact]
    public void LineLabelWritesFractionsWithoutTrailingZeros()
    {
        var account = new Account { Name = "Sales", AccountType = AccountType.OperatingRevenue };
        var entryLine = new EntryLine { Account = account, AccountId = 1, Amount = 6.1725m, Quantity = 1m };

        Assert.Equal("Sales for 6.1725", Labels.EntryLine(Options, entryLine));
    }

    [Fact]
    public void TypeLabelsOfSeveralTypes()
    {
        Assert.Equal(["Receivable", "Payable"], Labels.AccountTypes(Options, [AccountType.Receivable, AccountType.Payable]));
        Assert.Equal(["Journal Entry", "Client Invoice"], Labels.EntryKinds(Options, [EntryKind.Journal, EntryKind.Invoice]));
        Assert.Equal(["Debit", "Credit"], Labels.BalanceTypes(Options, [Side.Debit, Side.Credit]));
        Assert.Equal("Credit", Labels.BalanceType(Options, Side.Credit));
    }

    [Fact]
    public void EveryEntryKindIsLabelledByItsOption()
    {
        foreach (var kind in Enum.GetValues<EntryKind>())
        {
            Assert.Equal(Options.EntryNames[kind], Labels.EntryKind(Options, kind));
        }
    }

    [Fact]
    public void EntryDateAsAShortDate()
    {
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.EntryDate = new DateTime(2026, 12, 8, 14, 30, 0);

        Assert.Equal("Dec 8, 2026", entry.Date);
    }
}
