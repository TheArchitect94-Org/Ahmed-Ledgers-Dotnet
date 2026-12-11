using Accounting;
using Accounting.Models;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>The toString labels of upstream's Assignment, ClosingRate, ClosingTransaction, ReportingPeriod and LineItem models.</summary>
public class LabelsTests
{
    private static readonly AccountingOptions Options = new();

    [Fact]
    public void AssignmentLabel()
    {
        var assignment = new Assignment
        {
            Transaction = new ClientReceipt { TransactionNo = "RC01/0001" },
            AssignmentDate = new DateTime(2026, 12, 8),
        };

        Assert.Equal("Assigning RC01/0001 on 2026-12-08 00:00:00", Labels.Assignment(assignment));
        Assert.Equal("Assignment: Assigning RC01/0001 on 2026-12-08 00:00:00", Labels.Assignment(assignment, withType: true));
    }

    [Fact]
    public void ClosingRateLabel()
    {
        var closingRate = new ClosingRate
        {
            ReportingPeriod = new ReportingPeriod { CalendarYear = 2026 },
            ExchangeRate = new ExchangeRate { Rate = 1.5m, Currency = new Currency { CurrencyCode = "USD" } },
        };

        Assert.Equal("2026 USD at 1.5", Labels.ClosingRate(closingRate));
        Assert.Equal("ClosingRate: 2026 USD at 1.5", Labels.ClosingRate(closingRate, withType: true));
    }

    [Fact]
    public void ClosingRateLabelWritesWholeRatesWithoutDecimals()
    {
        var closingRate = new ClosingRate
        {
            ReportingPeriod = new ReportingPeriod { CalendarYear = 2025 },
            ExchangeRate = new ExchangeRate { Rate = 1.0000m, Currency = new Currency { CurrencyCode = "EUR" } },
        };

        Assert.Equal("2025 EUR at 1", Labels.ClosingRate(closingRate));
    }

    [Fact]
    public void ClosingTransactionLabel()
    {
        var closingTransaction = new ClosingTransaction
        {
            ReportingPeriod = new ReportingPeriod { CalendarYear = 2026 },
            Transaction = new ClientInvoice { TransactionNo = "IN01/0001" },
        };

        Assert.Equal(
            "2026 Forex Translation Transaction IN01/0001 for 100.00",
            Labels.ClosingTransaction(Options, closingTransaction, 100m));
        Assert.Equal(
            "ClosingTransaction: 2026 Forex Translation Transaction IN01/0001 for 100.00",
            Labels.ClosingTransaction(Options, closingTransaction, 100m, withType: true));
    }

    [Fact]
    public void ReportingPeriodLabel()
    {
        var period = new ReportingPeriod { CalendarYear = 2026 };

        Assert.Equal("2026", Labels.ReportingPeriod(period));
        Assert.Equal("ReportingPeriod: 2026", Labels.ReportingPeriod(period, withType: true));
    }

    [Fact]
    public void LineItemLabelUsesNetAmount()
    {
        var account = new Account { Name = "Sales", AccountType = AccountType.OperatingRevenue };
        var lineItem = new LineItem { Account = account, AccountId = 1, Amount = 50m, Quantity = 2m };

        Assert.Equal("Sales for 100", Labels.LineItem(Options, lineItem));
        Assert.Equal("LineItem: Sales for 100", Labels.LineItem(Options, lineItem, withType: true));
    }

    [Fact]
    public void LineItemLabelWritesFractionsAsPhpDoes()
    {
        var account = new Account { Name = "Sales", AccountType = AccountType.OperatingRevenue };
        var lineItem = new LineItem { Account = account, AccountId = 1, Amount = 6.1725m, Quantity = 1m };

        Assert.Equal("Sales for 6.1725", Labels.LineItem(Options, lineItem));
    }

    [Fact]
    public void TypeLabelsOfSeveralTypes()
    {
        Assert.Equal(["Receivable", "Payable"], Labels.AccountTypes(Options, [AccountType.Receivable, AccountType.Payable]));
        Assert.Equal(["Journal Entry", "Client Invoice"], Labels.TransactionTypes(Options, [TransactionType.JN, TransactionType.IN]));
        Assert.Equal(["Debit", "Credit"], Labels.BalanceTypes(Options, [EntryType.Debit, EntryType.Credit]));
        Assert.Equal("Credit", Labels.BalanceType(Options, EntryType.Credit));
    }

    [Theory]
    [InlineData(TransactionType.CS, typeof(CashSale))]
    [InlineData(TransactionType.IN, typeof(ClientInvoice))]
    [InlineData(TransactionType.CN, typeof(CreditNote))]
    [InlineData(TransactionType.RC, typeof(ClientReceipt))]
    [InlineData(TransactionType.CP, typeof(CashPurchase))]
    [InlineData(TransactionType.BL, typeof(SupplierBill))]
    [InlineData(TransactionType.DN, typeof(DebitNote))]
    [InlineData(TransactionType.PY, typeof(SupplierPayment))]
    [InlineData(TransactionType.CE, typeof(ContraEntry))]
    [InlineData(TransactionType.JN, typeof(JournalEntry))]
    public void TransactionClassOfEachType(TransactionType type, Type expected)
    {
        Assert.Equal(expected, Labels.TransactionClass(type));
    }

    [Fact]
    public void TransactionDateAsAShortDate()
    {
        var transaction = new JournalEntry { TransactionDate = new DateTime(2026, 12, 8, 14, 30, 0) };

        Assert.Equal("Dec 8, 2026", transaction.Date);
    }
}
