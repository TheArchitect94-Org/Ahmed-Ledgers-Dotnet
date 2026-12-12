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

/// <summary>A sales document: the main account is a receivable and the lines are operating revenue.</summary>
public abstract class SalesEntry : Entry
{
    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.CheckMain(options, EntryKind, account);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.CheckLine(options, EntryKind, account);
}

/// <summary>A purchase document: the main account is a payable and the lines are purchasable accounts.</summary>
public abstract class PurchaseEntry : Entry
{
    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.CheckMain(options, EntryKind, account);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.CheckLine(options, EntryKind, account);
}

/// <summary>Cash Sale (CS): a sale paid straight into a bank account.</summary>
public class CashSale : SalesEntry
{
    public CashSale() => FixCredited(Rules.CreditedOf(EntryKind.CashSale));

    public override EntryKind EntryKind => EntryKind.CashSale;
}

/// <summary>Client Invoice (IN): a sale on credit to a client.</summary>
public class SalesInvoice : SalesEntry
{
    public SalesInvoice() => FixCredited(Rules.CreditedOf(EntryKind.Invoice));

    public override EntryKind EntryKind => EntryKind.Invoice;
}

/// <summary>Credit Note (CN): reduces a client's receivable.</summary>
public class CreditNote : SalesEntry
{
    public CreditNote() => FixCredited(Rules.CreditedOf(EntryKind.CreditNote));

    public override EntryKind EntryKind => EntryKind.CreditNote;
}

/// <summary>Client Receipt (RC): cash received from a client.</summary>
public class SalesReceipt : Entry
{
    public SalesReceipt() => FixCredited(Rules.CreditedOf(EntryKind.Receipt));

    public override EntryKind EntryKind => EntryKind.Receipt;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.CheckMain(options, EntryKind, account);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.CheckLine(options, EntryKind, account);

    protected internal override void ValidateLine(EntryLine entryLine, AccountingOptions options) =>
        Rules.CheckTax(options, EntryKind, entryLine);
}

/// <summary>Cash Purchase (CP): a purchase paid straight from a bank account.</summary>
public class CashPurchase : PurchaseEntry
{
    public CashPurchase() => FixCredited(Rules.CreditedOf(EntryKind.CashPurchase));

    public override EntryKind EntryKind => EntryKind.CashPurchase;
}

/// <summary>Supplier Bill (BL): a purchase on credit from a supplier.</summary>
public class PurchaseBill : PurchaseEntry
{
    public PurchaseBill() => FixCredited(Rules.CreditedOf(EntryKind.Bill));

    public override EntryKind EntryKind => EntryKind.Bill;
}

/// <summary>Debit Note (DN): reduces a supplier's payable.</summary>
public class DebitNote : PurchaseEntry
{
    public DebitNote() => FixCredited(Rules.CreditedOf(EntryKind.DebitNote));

    public override EntryKind EntryKind => EntryKind.DebitNote;
}

/// <summary>Supplier Payment (PY): cash paid to a supplier.</summary>
public class PurchasePayment : Entry
{
    public PurchasePayment() => FixCredited(Rules.CreditedOf(EntryKind.Payment));

    public override EntryKind EntryKind => EntryKind.Payment;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.CheckMain(options, EntryKind, account);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.CheckLine(options, EntryKind, account);

    protected internal override void ValidateLine(EntryLine entryLine, AccountingOptions options) =>
        Rules.CheckTax(options, EntryKind, entryLine);
}

/// <summary>Contra Entry (CE): a transfer between bank accounts.</summary>
public class BankTransfer : Entry
{
    public BankTransfer() => FixCredited(Rules.CreditedOf(EntryKind.Contra));

    public override EntryKind EntryKind => EntryKind.Contra;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.CheckMain(options, EntryKind, account);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.CheckLine(options, EntryKind, account);

    protected internal override void ValidateLine(EntryLine entryLine, AccountingOptions options) =>
        Rules.CheckTax(options, EntryKind, entryLine);
}

/// <summary>Journal Entry (JN): any combination of accounts.</summary>
public class JournalEntry : Entry
{
    public JournalEntry() => Credited = true;

    public override EntryKind EntryKind => EntryKind.Journal;

    public override bool AddLine(EntryLine entryLine)
    {
        if (Compound && entryLine.GetTaxes().Count > 0)
        {
            throw new MultipleTaxError("Compound Journal Entries cannot have Tax");
        }

        return base.AddLine(entryLine);
    }

    protected internal override void ValidateBeforeSave(AccountingOptions options)
    {
        if (Compound && MainAccountAmount == 0)
        {
            throw new MissingMainAccountAmount();
        }
    }
}
