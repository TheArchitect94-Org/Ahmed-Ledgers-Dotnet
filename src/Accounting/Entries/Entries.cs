using Accounting.Exceptions;
using Accounting.Models;

namespace Accounting.Entries;

internal static class Rules
{
    internal static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    internal static string TypeLabel(AccountingOptions options, EntryKind type) =>
        options.EntryNames.TryGetValue(type, out var label) ? label : EntryKinds.Code(type);

    internal static void RequireMain(AccountingOptions options, EntryKind type, Account? account, AccountType required)
    {
        if (account is null || account.AccountType != required)
        {
            throw new MainAccount(TypeLabel(options, type), Label(options, required));
        }
    }

    internal static void RequireLine(AccountingOptions options, EntryKind type, Account account, params AccountType[] allowed)
    {
        if (!allowed.Contains(account.AccountType))
        {
            throw new LineAccount(TypeLabel(options, type), string.Join(", ", allowed.Select(a => Label(options, a))));
        }
    }

    internal static void RequireNoTax(AccountingOptions options, EntryKind type, EntryLine entryLine)
    {
        if (entryLine.EffectiveTaxTotal > 0)
        {
            throw new TaxCharge(TypeLabel(options, type));
        }
    }

    internal static bool CreditedOf(EntryKind type) => EntryKindRegistry.For(type).MainSide == Side.Credit;

    internal static void CheckMain(AccountingOptions options, EntryKind type, Account? account)
    {
        var types = EntryKindRegistry.For(type).MainAccountTypes;
        if (types.Length > 0)
        {
            RequireMain(options, type, account, types.Single());
        }
    }

    internal static void CheckLine(AccountingOptions options, EntryKind type, Account account)
    {
        var types = EntryKindRegistry.For(type).LineAccountTypes;
        if (types.Length > 0)
        {
            RequireLine(options, type, account, types);
        }
    }

    internal static void CheckTax(AccountingOptions options, EntryKind type, EntryLine entryLine)
    {
        if (!EntryKindRegistry.For(type).AllowsTax)
        {
            RequireNoTax(options, type, entryLine);
        }
    }
}

/// <summary>Cash Sale (CS): a sale paid straight into a bank account.</summary>
public class CashSale : Entry
{
    public CashSale() : base(EntryKind.CashSale)
    {
    }
}

/// <summary>Client Invoice (IN): a sale on credit to a client.</summary>
public class SalesInvoice : Entry
{
    public SalesInvoice() : base(EntryKind.Invoice)
    {
    }
}

/// <summary>Credit Note (CN): reduces a client's receivable.</summary>
public class CreditNote : Entry
{
    public CreditNote() : base(EntryKind.CreditNote)
    {
    }
}

/// <summary>Client Receipt (RC): cash received from a client.</summary>
public class SalesReceipt : Entry
{
    public SalesReceipt() : base(EntryKind.Receipt)
    {
    }
}

/// <summary>Cash Purchase (CP): a purchase paid straight from a bank account.</summary>
public class CashPurchase : Entry
{
    public CashPurchase() : base(EntryKind.CashPurchase)
    {
    }
}

/// <summary>Supplier Bill (BL): a purchase on credit from a supplier.</summary>
public class PurchaseBill : Entry
{
    public PurchaseBill() : base(EntryKind.Bill)
    {
    }
}

/// <summary>Debit Note (DN): reduces a supplier's payable.</summary>
public class DebitNote : Entry
{
    public DebitNote() : base(EntryKind.DebitNote)
    {
    }
}

/// <summary>Supplier Payment (PY): cash paid to a supplier.</summary>
public class PurchasePayment : Entry
{
    public PurchasePayment() : base(EntryKind.Payment)
    {
    }
}

/// <summary>Contra Entry (CE): a transfer between bank accounts.</summary>
public class BankTransfer : Entry
{
    public BankTransfer() : base(EntryKind.Contra)
    {
    }
}

/// <summary>Journal Entry (JN): any combination of accounts.</summary>
public class JournalEntry : Entry
{
    public JournalEntry() : base(EntryKind.Journal)
    {
    }
}
