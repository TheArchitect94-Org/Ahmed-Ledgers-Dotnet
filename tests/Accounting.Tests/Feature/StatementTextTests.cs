using Accounting;
using Accounting.Reports;

namespace Accounting.Tests.Feature;

/// <summary>
/// The text of the statements (<c>ToText</c>). The expected texts are the output of upstream's <c>toString</c> methods of
/// BalanceSheet, IncomeStatement and CashFlowStatement (PHP 8.4) for the fixed totals set up in each test.
/// </summary>
public class StatementTextTests
{
    private const string BalanceSheetText = """

Test Entity
Balance Sheet
For the Period: Jan 01 2026 to Dec 31 2026

Assets
    Non Current Asset        1234.5
    Bank        2300.5
    Receivable        450.25
                        ---------------
Total Assets                3985.25

Liabilities
    Payable        800
    Current Liability        120.5
                        ---------------
Total Liabilities                920.5

Reconciliation
    Reconciliation        100
                        ---------------
Total Reconciliation                100
                        ---------------
Net Assets                3164.75
                        ===============

Equity
    Equity        2000
    Net Profit        -999.75
                        ---------------
Total Equity                1000.25
                        ===============

""";

    private const string IncomeStatementText = """

Test Entity
Income Statement
For the Period: Jan 01 2026 to Dec 31 2026

Operating Revenues
    Operating Revenue        5000

Operating Expenses
    Operating Expense        1800.25
                        ---------------
Gross Profit                3199.75

Non Operating Revenues
    Non Operating Revenue        250.25
                        ---------------
Total Revenue                3450

Non Operating Expenses
    Direct Expense        300
    Overhead Expense        150.5
                        ---------------
Total Non Operating Expenses    450.5
                        ---------------
Net Profit                2999.5
                        ===============

""";

    private const string CashFlowStatementText = """

Test Entity
Cash Flow Statement
For the Period: Jan 01 2026 to Dec 31 2026

Operations Cash Flow
    Net Profit        2999.5
    Provisions        120
    Receivables        -300.25
    Payables        80
    Taxation        -15.5
    Current Assets        40
    Current Liabilities        0
                        ---------------
Total Operations Cash Flow    2923.75

Investment Cash Flow
    Non Current Assets        -1000
                        ---------------
Total Investment Cash Flow    -1000

Financing Cash Flow
    Non Current Liabilities        500
    Equity        250
                        ---------------
Total Financing Cash Flow    750

Net Cash Flow
    Beginning Cash balance        4000
    Net Cash Flow        2673.75
                        ---------------
Ending Cash balance    6673.75
                        ===============

                        ---------------
Cashbook balance    6000.5
                        ===============

""";

    [Fact]
    public async Task BalanceSheetTextMatchesUpstreamPrintOutput()
    {
        await using var h = await Harness.CreateAsync();
        var sheet = new BalanceSheet(h.Db, h.Entity, new DateTime(2026, 12, 31));
        sheet.Balances[Statements.Assets] = new()
        {
            ["NON_CURRENT_ASSET"] = 1234.5m,
            ["BANK"] = 2300.5m,
            ["RECEIVABLE"] = 450.25m,
        };
        sheet.Balances[Statements.Liabilities] = new()
        {
            ["PAYABLE"] = -800m,
            ["CURRENT_LIABILITY"] = -120.5m,
        };
        sheet.Balances[Statements.Equity] = new()
        {
            ["EQUITY"] = -2000m,
            ["NET_PROFIT"] = 999.75m,
        };
        sheet.Balances[Statements.Reconciliation] = new() { ["RECONCILIATION"] = 100m };
        sheet.Totals[Statements.Assets] = 3985.25m;
        sheet.Totals[Statements.Liabilities] = -920.5m;
        sheet.Totals[Statements.Equity] = -2000m;
        sheet.Totals[Statements.Reconciliation] = 100m;
        sheet.Results[Statements.NetAssets] = 3164.75m;
        sheet.Results[Statements.TotalEquity] = 1000.25m;

        Assert.Equal(BalanceSheetText, sheet.ToText());
    }

    [Fact]
    public async Task IncomeStatementTextMatchesUpstreamPrintOutput()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new IncomeStatement(h.Db, h.Entity, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        statement.Balances[Statements.OperatingRevenues] = new() { ["OPERATING_REVENUE"] = -5000m };
        statement.Balances[Statements.NonOperatingRevenues] = new() { ["NON_OPERATING_REVENUE"] = -250.25m };
        statement.Balances[Statements.OperatingExpenses] = new() { ["OPERATING_EXPENSE"] = 1800.25m };
        statement.Balances[Statements.NonOperatingExpenses] = new() { ["DIRECT_EXPENSE"] = 300m, ["OVERHEAD_EXPENSE"] = 150.5m };
        statement.Totals[Statements.OperatingRevenues] = -5000m;
        statement.Totals[Statements.NonOperatingRevenues] = -250.25m;
        statement.Totals[Statements.OperatingExpenses] = 1800.25m;
        statement.Totals[Statements.NonOperatingExpenses] = 450.5m;
        statement.Results[Statements.GrossProfit] = 3199.75m;
        statement.Results[Statements.TotalRevenue] = 3450m;
        statement.Results[Statements.NetProfit] = 2999.5m;

        Assert.Equal(IncomeStatementText, statement.ToText());
    }

    [Fact]
    public async Task CashFlowStatementTextMatchesUpstreamPrintOutput()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new CashFlowStatement(h.Db, h.Entity, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        statement.Balances[Statements.Profit] = 2999.5m;
        statement.Balances[Statements.Provisions] = 120m;
        statement.Balances[Statements.Receivables] = -300.25m;
        statement.Balances[Statements.Payables] = 80m;
        statement.Balances[Statements.Taxation] = -15.5m;
        statement.Balances[Statements.CurrentAssets] = 40m;
        statement.Balances[Statements.CurrentLiabilities] = 0m;
        statement.Balances[Statements.NonCurrentAssets] = -1000m;
        statement.Balances[Statements.NonCurrentLiabilities] = 500m;
        statement.Balances[Statements.Equity] = 250m;
        statement.Balances[Statements.StartCashBalance] = 4000m;
        statement.Balances[Statements.NetCashFlow] = 2673.75m;
        statement.Results[Statements.OperationsCashFlow] = 2923.75m;
        statement.Results[Statements.InvestmentCashFlow] = -1000m;
        statement.Results[Statements.FinancingCashFlow] = 750m;
        statement.Results[Statements.EndCashBalance] = 6673.75m;
        statement.Results[Statements.CashbookBalance] = 6000.5m;

        Assert.Equal(CashFlowStatementText, statement.ToText());
    }

    [Fact]
    public async Task EachStatementTextHasItsTitleBeforeAndAfterGettingSections()
    {
        await using var h = await Harness.CreateAsync();

        var sheet = new BalanceSheet(h.Db, h.Entity);
        var income = new IncomeStatement(h.Db, h.Entity);
        var cashFlow = new CashFlowStatement(h.Db, h.Entity);

        // Before GetSectionsAsync the maps are empty, and the text still has its title
        Assert.Contains("Balance Sheet", sheet.ToText());
        Assert.Contains("Income Statement", income.ToText());
        Assert.Contains("Cash Flow Statement", cashFlow.ToText());

        await sheet.GetSectionsAsync();
        await income.GetSectionsAsync();
        await cashFlow.GetSectionsAsync();

        Assert.Contains("Balance Sheet", sheet.ToText());
        Assert.Contains("Income Statement", income.ToText());
        Assert.Contains("Cash Flow Statement", cashFlow.ToText());
    }

    [Fact]
    public async Task TextWriterOverloadWritesTheSameText()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new IncomeStatement(h.Db, h.Entity);
        await statement.GetSectionsAsync();

        var writer = new StringWriter();
        statement.ToText(writer);

        Assert.Equal(statement.ToText(), writer.ToString());
    }
}
