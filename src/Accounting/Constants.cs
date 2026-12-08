namespace Accounting;

/// <summary>Account types. Stored as their upper snake case name (e.g. <c>NON_CURRENT_ASSET</c>), as in the Laravel package.</summary>
public enum AccountType
{
    NonCurrentAsset = 1,
    ContraAsset,
    Inventory,
    Bank,
    CurrentAsset,
    Receivable,
    NonCurrentLiability,
    Control,
    CurrentLiability,
    Payable,
    Equity,
    OperatingRevenue,
    OperatingExpense,
    NonOperatingRevenue,
    DirectExpense,
    OverheadExpense,
    OtherExpense,
    Reconciliation,
}

/// <summary>Transaction types, stored as their two letter code (CS, IN, ...).</summary>
public enum TransactionType
{
    /// <summary>Cash Sale</summary>
    CS = 1,
    /// <summary>Client Invoice</summary>
    IN,
    /// <summary>Credit Note</summary>
    CN,
    /// <summary>Client Receipt</summary>
    RC,
    /// <summary>Cash Purchase</summary>
    CP,
    /// <summary>Supplier Bill</summary>
    BL,
    /// <summary>Debit Note</summary>
    DN,
    /// <summary>Supplier Payment</summary>
    PY,
    /// <summary>Contra Entry</summary>
    CE,
    /// <summary>Journal Entry</summary>
    JN,
}

/// <summary>Debit or credit. Stored as "D" or "C" (ledger entry_type and balance_type).</summary>
public enum EntryType
{
    Debit = 1,
    Credit = 2,
}

/// <summary>Reporting period status. Stored as OPEN, CLOSED or ADJUSTING.</summary>
public enum PeriodStatus
{
    Open = 1,
    Closed,
    Adjusting,
}

/// <summary>Kinds of record that can be cleared by an assignment. Stored as the morph type string.</summary>
public static class ClearableType
{
    public const string Transaction = "Transaction";
    public const string Balance = "Balance";
}
