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
}

/// <summary>A sales document: the main account is a receivable and the lines are operating revenue.</summary>
public abstract class SalesEntry : Entry
{
    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind, account, AccountType.Receivable);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, EntryKind, account, AccountType.OperatingRevenue);
}

/// <summary>A purchase document: the main account is a payable and the lines are purchasable accounts.</summary>
public abstract class PurchaseEntry : Entry
{
    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind, account, AccountType.Payable);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, EntryKind, account, Account.Purchasables.ToArray());
}

/// <summary>Cash Sale (CS): a sale paid straight into a bank account.</summary>
public class CashSale : SalesEntry
{
    public CashSale() => FixCredited(false);

    public override EntryKind EntryKind => EntryKind.CashSale;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind.CashSale, account, AccountType.Bank);
}

/// <summary>Client Invoice (IN): a sale on credit to a client.</summary>
public class SalesInvoice : SalesEntry
{
    public SalesInvoice() => FixCredited(false);

    public override EntryKind EntryKind => EntryKind.Invoice;
}

/// <summary>Credit Note (CN): reduces a client's receivable.</summary>
public class CreditNote : SalesEntry
{
    public CreditNote() => FixCredited(true);

    public override EntryKind EntryKind => EntryKind.CreditNote;
}

/// <summary>Client Receipt (RC): cash received from a client.</summary>
public class SalesReceipt : Entry
{
    public SalesReceipt() => FixCredited(true);

    public override EntryKind EntryKind => EntryKind.Receipt;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind.Receipt, account, AccountType.Receivable);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, EntryKind.Receipt, account, AccountType.Bank);

    protected internal override void ValidateLine(EntryLine entryLine, AccountingOptions options) =>
        Rules.RequireNoTax(options, EntryKind.Receipt, entryLine);
}

/// <summary>Cash Purchase (CP): a purchase paid straight from a bank account.</summary>
public class CashPurchase : PurchaseEntry
{
    public CashPurchase() => FixCredited(true);

    public override EntryKind EntryKind => EntryKind.CashPurchase;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind.CashPurchase, account, AccountType.Bank);
}

/// <summary>Supplier Bill (BL): a purchase on credit from a supplier.</summary>
public class PurchaseBill : PurchaseEntry
{
    public PurchaseBill() => FixCredited(true);

    public override EntryKind EntryKind => EntryKind.Bill;
}

/// <summary>Debit Note (DN): reduces a supplier's payable.</summary>
public class DebitNote : PurchaseEntry
{
    public DebitNote() => FixCredited(false);

    public override EntryKind EntryKind => EntryKind.DebitNote;
}

/// <summary>Supplier Payment (PY): cash paid to a supplier.</summary>
public class PurchasePayment : Entry
{
    public PurchasePayment() => FixCredited(false);

    public override EntryKind EntryKind => EntryKind.Payment;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind.Payment, account, AccountType.Payable);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, EntryKind.Payment, account, AccountType.Bank);

    protected internal override void ValidateLine(EntryLine entryLine, AccountingOptions options) =>
        Rules.RequireNoTax(options, EntryKind.Payment, entryLine);
}

/// <summary>Contra Entry (CE): a transfer between bank accounts.</summary>
public class BankTransfer : Entry
{
    public BankTransfer() => FixCredited(false);

    public override EntryKind EntryKind => EntryKind.Contra;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, EntryKind.Contra, account, AccountType.Bank);

    protected internal override void ValidateLineAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, EntryKind.Contra, account, AccountType.Bank);

    protected internal override void ValidateLine(EntryLine entryLine, AccountingOptions options) =>
        Rules.RequireNoTax(options, EntryKind.Contra, entryLine);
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
