using System.Security.Cryptography;

namespace Ahmed.Ledgers;

/// <summary>Configuration for the library.</summary>
public sealed class LedgerOptions
{
    /// <summary>Table name prefix (config: table_prefix).</summary>
    public string TablePrefix { get; set; } = "accounting_";

    /// <summary>Decimal places of an exchange rate (config: forex_scale).</summary>
    public int ForexScale { get; set; } = 4;

    /// <summary>Hash algorithm for posting integrity hashes.</summary>
    public HashAlgorithmName HashingAlgorithm { get; set; } = HashAlgorithmName.SHA256;

    /// <summary>Seed for the first posting hash in the chain.</summary>
    public string? HashSeed { get; set; }

    /// <summary>Account types whose accounts reject entries and balances in another currency.</summary>
    public List<AccountType> SingleCurrency { get; set; } = [AccountType.Bank];

    /// <summary>Account types whose entry main accounts and line accounts must name a cost centre.</summary>
    public IReadOnlyCollection<AccountType> CostCentreRequiredFor { get; set; } = [];

    /// <summary>Account types whose entry main accounts and line accounts must name a party.</summary>
    public IReadOnlyCollection<AccountType> PartyRequiredFor { get; set; } = [];

    /// <summary>Default account code base per account type (config: account_codes).</summary>
    public Dictionary<AccountType, int> AccountCodes { get; set; } = new()
    {
        [AccountType.NonCurrentAsset] = 0,
        [AccountType.ContraAsset] = 100,
        [AccountType.Inventory] = 200,
        [AccountType.Bank] = 300,
        [AccountType.CurrentAsset] = 400,
        [AccountType.Receivable] = 500,
        [AccountType.NonCurrentLiability] = 2000,
        [AccountType.Control] = 2100,
        [AccountType.CurrentLiability] = 2200,
        [AccountType.Payable] = 2400,
        [AccountType.Equity] = 3000,
        [AccountType.OperatingRevenue] = 4000,
        [AccountType.NonOperatingRevenue] = 4500,
        [AccountType.OperatingExpense] = 5000,
        [AccountType.DirectExpense] = 6000,
        [AccountType.OverheadExpense] = 7000,
        [AccountType.OtherExpense] = 8000,
        [AccountType.Reconciliation] = 9000,
    };

    /// <summary>Labels of account types (config: accounts).</summary>
    public Dictionary<AccountType, string> AccountNames { get; set; } = new()
    {
        [AccountType.NonCurrentAsset] = "Non Current Asset",
        [AccountType.ContraAsset] = "Contra Asset",
        [AccountType.Inventory] = "Inventory",
        [AccountType.Bank] = "Bank",
        [AccountType.CurrentAsset] = "Current Asset",
        [AccountType.Receivable] = "Receivable",
        [AccountType.NonCurrentLiability] = "Non Current Liability",
        [AccountType.Control] = "Control",
        [AccountType.CurrentLiability] = "Current Liability",
        [AccountType.Payable] = "Payable",
        [AccountType.Reconciliation] = "Reconciliation",
        [AccountType.Equity] = "Equity",
        [AccountType.OperatingRevenue] = "Operating Revenue",
        [AccountType.OperatingExpense] = "Operating Expense",
        [AccountType.NonOperatingRevenue] = "Non Operating Revenue",
        [AccountType.DirectExpense] = "Direct Expense",
        [AccountType.OverheadExpense] = "Overhead Expense",
        [AccountType.OtherExpense] = "Other Expense",
    };

    /// <summary>Labels of entry kinds (config: entries).</summary>
    public Dictionary<EntryKind, string> EntryNames { get; set; } = new()
    {
        [EntryKind.CashSale] = "Cash Sale",
        [EntryKind.Invoice] = "Client Invoice",
        [EntryKind.CreditNote] = "Credit Note",
        [EntryKind.Receipt] = "Client Receipt",
        [EntryKind.CashPurchase] = "Cash Purchase",
        [EntryKind.Bill] = "Supplier Bill",
        [EntryKind.DebitNote] = "Debit Note",
        [EntryKind.Payment] = "Supplier Payment",
        [EntryKind.Contra] = "Contra Entry",
        [EntryKind.Journal] = "Journal Entry",
    };

    /// <summary>Labels of statement sections, headings and results, keyed by the <see cref="Statements"/> constants.</summary>
    public Dictionary<string, string> StatementNames { get; set; } = new()
    {
        [Statements.IncomeStatement] = "Income Statement",
        [Statements.OperatingRevenues] = "Operating Revenues",
        [Statements.NonOperatingRevenues] = "Non Operating Revenues",
        [Statements.OperatingExpenses] = "Operating Expenses",
        [Statements.NonOperatingExpenses] = "Non Operating Expenses",
        [Statements.GrossProfit] = "Gross Profit",
        [Statements.TotalRevenue] = "Total Revenue",
        [Statements.TotalExpenses] = "Total Expenses",
        [Statements.NetProfit] = "Net Profit",

        [Statements.BalanceSheet] = "Balance Sheet",
        [Statements.Assets] = "Assets",
        [Statements.Liabilities] = "Liabilities",
        [Statements.Equity] = "Equity",
        [Statements.Reconciliation] = "Reconciliation",
        [Statements.TotalAssets] = "Total Assets",
        [Statements.TotalLiabilities] = "Total Liabilities",
        [Statements.NetAssets] = "Net Assets",
        [Statements.TotalReconciliation] = "Total Reconciliation",
        [Statements.TotalEquity] = "Total Equity",

        [Statements.TrialBalance] = "Trial Balance",

        [Statements.Provisions] = "Provisions",
        [Statements.Receivables] = "Receivables",
        [Statements.Payables] = "Payables",
        [Statements.CurrentAssets] = "Current Assets",
        [Statements.CurrentLiabilities] = "Current Liabilities",
        [Statements.Taxation] = "Taxation",
        [Statements.NonCurrentAssets] = "Non Current Assets",
        [Statements.NonCurrentLiabilities] = "Non Current Liabilities",
        [Statements.CashFlowStatement] = "Cash Flow Statement",
        [Statements.OperationsCashFlow] = "Operations Cash Flow",
        [Statements.InvestmentCashFlow] = "Investment Cash Flow",
        [Statements.FinancingCashFlow] = "Financing Cash Flow",
        [Statements.NetCashFlow] = "Net Cash Flow",
        [Statements.Profit] = "Net Profit",
        [Statements.StartCashBalance] = "Beginning Cash balance",
        [Statements.EndCashBalance] = "Ending Cash balance",
        [Statements.CashbookBalance] = "Cashbook balance",
    };

    /// <summary>Labels of balance types (config: balances).</summary>
    public Dictionary<Side, string> BalanceNames { get; set; } = new()
    {
        [Side.Debit] = "Debit",
        [Side.Credit] = "Credit",
    };

    /// <summary>Labels of period statuses (config: period_status).</summary>
    public Dictionary<PeriodStatus, string> PeriodStatusNames { get; set; } = new()
    {
        [PeriodStatus.Open] = "Open",
        [PeriodStatus.Closed] = "Closed",
        [PeriodStatus.Adjusting] = "Adjusting",
    };

    /// <summary>Account types that make up each section of each statement, keyed by section name.</summary>
    public Dictionary<string, AccountType[]> StatementSections { get; set; } = new()
    {
        // Balance sheet
        [Statements.Assets] = [AccountType.NonCurrentAsset, AccountType.ContraAsset, AccountType.Inventory, AccountType.Bank, AccountType.CurrentAsset, AccountType.Receivable],
        [Statements.Liabilities] = [AccountType.NonCurrentLiability, AccountType.Control, AccountType.CurrentLiability, AccountType.Payable],
        [Statements.Equity] = [AccountType.Equity],
        [Statements.Reconciliation] = [AccountType.Reconciliation],

        // Income statement
        [Statements.OperatingRevenues] = [AccountType.OperatingRevenue],
        [Statements.NonOperatingRevenues] = [AccountType.NonOperatingRevenue],
        [Statements.OperatingExpenses] = [AccountType.OperatingExpense],
        [Statements.NonOperatingExpenses] = [AccountType.DirectExpense, AccountType.OverheadExpense, AccountType.OtherExpense],

        // Cash flow statement
        [Statements.Provisions] = [AccountType.ContraAsset],
        [Statements.Receivables] = [AccountType.Receivable],
        [Statements.Payables] = [AccountType.Payable],
        [Statements.CurrentAssets] = [AccountType.Inventory, AccountType.CurrentAsset],
        [Statements.CurrentLiabilities] = [AccountType.CurrentLiability, AccountType.Reconciliation],
        [Statements.Taxation] = [AccountType.Control],
        [Statements.NonCurrentAssets] = [AccountType.NonCurrentAsset],
        [Statements.NonCurrentLiabilities] = [AccountType.NonCurrentLiability],
        [Statements.NetCashFlow] = [AccountType.Bank],
    };

    /// <summary>Aging schedule brackets in order.</summary>
    public List<AgingBracket> AgingScheduleBrackets { get; set; } =
    [
        new("current", 30),
        new("31 - 90 days", 90),
        new("91 - 180 days", 180),
        new("181 - 270 days", 270),
        new("271 - 365 days", 365),
        new("365+ (bad debts)", null),
    ];

    /// <summary>Days from an entry's date to its due date, used by open items when an entry has no term of its own.</summary>
    public int DefaultCreditTermDays { get; set; } = 30;

    /// <summary>Configured locales.</summary>
    public List<string> Locales { get; set; } = ["en_GB", "ar_BH"];

    /// <summary>Throws if the options cannot be used for posting or verifying postings.</summary>
    public void EnsureHashingConfigured()
    {
        if (string.IsNullOrEmpty(HashSeed))
        {
            throw new InvalidOperationException(
                "LedgerOptions.HashSeed must be set before posting or verifying postings. It is the seed of the posting hash chain, the application's secret key for hashing, and it must stay the same once postings exist.");
        }
    }
}

/// <summary>One aging bracket: a label and its upper limit in days (null for the open ended bracket).</summary>
public sealed record AgingBracket(string Label, int? Days);

/// <summary>Keys of the statement section and result names used in <see cref="LedgerOptions.StatementNames"/>.</summary>
public static class Statements
{
    public const string IncomeStatement = "INCOME_STATEMENT";
    public const string OperatingRevenues = "OPERATING_REVENUES";
    public const string NonOperatingRevenues = "NON_OPERATING_REVENUES";
    public const string OperatingExpenses = "OPERATING_EXPENSES";
    public const string NonOperatingExpenses = "NON_OPERATING_EXPENSES";
    public const string GrossProfit = "GROSS_PROFIT";
    public const string TotalRevenue = "TOTAL_REVENUE";
    public const string TotalExpenses = "TOTAL_EXPENSES";
    public const string NetProfit = "NET_PROFIT";

    public const string BalanceSheet = "BALANCE_SHEET";
    public const string Assets = "ASSETS";
    public const string Liabilities = "LIABILITIES";
    public const string Equity = "EQUITY";
    public const string Reconciliation = "RECONCILIATION";
    public const string TotalAssets = "TOTAL_ASSETS";
    public const string TotalLiabilities = "TOTAL_LIABILITIES";
    public const string NetAssets = "NET_ASSETS";
    public const string TotalReconciliation = "TOTAL_RECONCILIATION";
    public const string TotalEquity = "TOTAL_EQUITY";

    public const string TrialBalance = "TRIAL_BALANCE";

    public const string CashFlowStatement = "CASH_FLOW_STATEMENT";
    public const string Provisions = "PROVISIONS";
    public const string Receivables = "RECEIVABLES";
    public const string Payables = "PAYABLES";
    public const string CurrentAssets = "CURRENT_ASSETS";
    public const string CurrentLiabilities = "CURRENT_LIABILITIES";
    public const string Taxation = "TAXATION";
    public const string NonCurrentAssets = "NON_CURRENT_ASSETS";
    public const string NonCurrentLiabilities = "NON_CURRENT_LIABILITIES";
    public const string OperationsCashFlow = "OPERATIONS_CASH_FLOW";
    public const string InvestmentCashFlow = "INVESTMENT_CASH_FLOW";
    public const string FinancingCashFlow = "FINANCING_CASH_FLOW";
    public const string NetCashFlow = "NET_CASH_FLOW";
    public const string Profit = "PROFIT";
    public const string StartCashBalance = "START_CASH_BALANCE";
    public const string EndCashBalance = "END_CASH_BALANCE";
    public const string CashbookBalance = "CASHBOOK_BALANCE";
}
