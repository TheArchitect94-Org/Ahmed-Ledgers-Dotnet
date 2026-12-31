namespace Ahmed.Ledgers;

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

/// <summary>Entry kinds, stored as their two letter code (CS, IN, ...).</summary>
public enum EntryKind
{
    CashSale = 1,
    Invoice,
    CreditNote,
    Receipt,
    CashPurchase,
    Bill,
    DebitNote,
    Payment,
    Contra,
    Journal,
}

/// <summary>The two letter codes under which entry kinds are stored and numbered.</summary>
public static class EntryKinds
{
    /// <summary>The code of an entry kind, for example <c>IN</c> for an invoice.</summary>
    public static string Code(EntryKind kind) => kind switch
    {
        EntryKind.CashSale => "CS",
        EntryKind.Invoice => "IN",
        EntryKind.CreditNote => "CN",
        EntryKind.Receipt => "RC",
        EntryKind.CashPurchase => "CP",
        EntryKind.Bill => "BL",
        EntryKind.DebitNote => "DN",
        EntryKind.Payment => "PY",
        EntryKind.Contra => "CE",
        EntryKind.Journal => "JN",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There is no code for this entry kind."),
    };

    internal static EntryKind FromCode(string code)
    {
        foreach (var kind in Enum.GetValues<EntryKind>())
        {
            if (string.Equals(Code(kind), code, StringComparison.Ordinal))
            {
                return kind;
            }
        }

        throw new InvalidOperationException($"'{code}' is not a valid {nameof(EntryKind)} code.");
    }
}

/// <summary>Debit or credit.</summary>
public enum Side
{
    Debit = 1,
    Credit = 2,
}

/// <summary>Period status.</summary>
public enum PeriodStatus
{
    Open = 1,
    Closed,
    Adjusting,
}

/// <summary>Kinds of source document that support entries.</summary>
public enum DocumentKind
{
    Invoice = 1,
    Receipt,
    Statement,
    Contract,
    Voucher,
    Other,
}

/// <summary>Kinds of party. Undefined is refused: a party's Kind must be set explicitly.</summary>
public enum PartyKind
{
    Undefined = 0,
    Person = 1,
    Organisation,
    Other,
}

/// <summary>Kinds of record that can be cleared by a settlement.</summary>
public static class SettlementTarget
{
    public const string Entry = "Entry";
    public const string Balance = "Balance";
}
