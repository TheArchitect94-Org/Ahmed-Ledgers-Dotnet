namespace Accounting;

/// <summary>Account types.</summary>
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
    CS = 1,
    IN,
    CN,
    RC,
    CP,
    BL,
    DN,
    PY,
    CE,
    JN,
}

/// <summary>Debit or credit.</summary>
public enum EntryType
{
    Debit = 1,
    Credit = 2,
}

/// <summary>Reporting period status.</summary>
public enum PeriodStatus
{
    Open = 1,
    Closed,
    Adjusting,
}

/// <summary>Kinds of record that can be cleared by an assignment.</summary>
public static class ClearableType
{
    public const string Transaction = "Transaction";
    public const string Balance = "Balance";
}
