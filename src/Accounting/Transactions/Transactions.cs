using Accounting.Exceptions;
using Accounting.Models;

namespace Accounting.Transactions;

/// <summary>The account type rules shared by the transaction subtypes.</summary>
internal static class Rules
{
    internal static readonly AccountType[] Purchasables =
    [
        AccountType.OperatingExpense,
        AccountType.DirectExpense,
        AccountType.OverheadExpense,
        AccountType.OtherExpense,
        AccountType.NonCurrentAsset,
        AccountType.CurrentAsset,
        AccountType.Inventory,
    ];

    internal static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    /// <summary>The transaction type's name, as its messages show it (Client Invoice for IN).</summary>
    internal static string TypeLabel(AccountingOptions options, TransactionType type) =>
        options.TransactionNames.TryGetValue(type, out var label) ? label : type.ToString();

    internal static void RequireMain(AccountingOptions options, TransactionType type, Account? account, AccountType required)
    {
        if (account is null || account.AccountType != required)
        {
            throw new MainAccount(TypeLabel(options, type), Label(options, required));
        }
    }

    internal static void RequireLine(AccountingOptions options, TransactionType type, Account account, params AccountType[] allowed)
    {
        if (!allowed.Contains(account.AccountType))
        {
            throw new LineItemAccount(TypeLabel(options, type), string.Join(", ", allowed.Select(a => Label(options, a))));
        }
    }

    internal static void RequireNoVat(AccountingOptions options, TransactionType type, LineItem lineItem)
    {
        if (lineItem.VatTotal > 0)
        {
            throw new VatCharge(TypeLabel(options, type));
        }
    }
}

/// <summary>A sales document: the main account is a receivable and the line items are operating revenue.</summary>
public abstract class SellingTransaction : Transaction
{
    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType, account, AccountType.Receivable);

    protected internal override void ValidateLineItemAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, TransactionType, account, AccountType.OperatingRevenue);
}

/// <summary>A purchase document: the main account is a payable and the line items are purchasable accounts.</summary>
public abstract class BuyingTransaction : Transaction
{
    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType, account, AccountType.Payable);

    protected internal override void ValidateLineItemAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, TransactionType, account, Rules.Purchasables);
}

/// <summary>Cash Sale (CS): a sale paid straight into a bank account.</summary>
public class CashSale : SellingTransaction
{
    public CashSale() => Credited = false;

    public override TransactionType TransactionType => TransactionType.CS;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType.CS, account, AccountType.Bank);
}

/// <summary>Client Invoice (IN): a sale on credit to a client.</summary>
public class ClientInvoice : SellingTransaction
{
    public ClientInvoice() => Credited = false;

    public override TransactionType TransactionType => TransactionType.IN;
}

/// <summary>Credit Note (CN): reduces a client's receivable.</summary>
public class CreditNote : SellingTransaction
{
    public CreditNote() => Credited = true;

    public override TransactionType TransactionType => TransactionType.CN;
}

/// <summary>Client Receipt (RC): cash received from a client. Line items are bank accounts and may not carry VAT.</summary>
public class ClientReceipt : Transaction
{
    public ClientReceipt() => Credited = true;

    public override TransactionType TransactionType => TransactionType.RC;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType.RC, account, AccountType.Receivable);

    protected internal override void ValidateLineItemAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, TransactionType.RC, account, AccountType.Bank);

    protected internal override void ValidateLineItem(LineItem lineItem, AccountingOptions options) =>
        Rules.RequireNoVat(options, TransactionType.RC, lineItem);
}

/// <summary>Cash Purchase (CP): a purchase paid straight from a bank account.</summary>
public class CashPurchase : BuyingTransaction
{
    public CashPurchase() => Credited = true;

    public override TransactionType TransactionType => TransactionType.CP;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType.CP, account, AccountType.Bank);
}

/// <summary>Supplier Bill (BL): a purchase on credit from a supplier.</summary>
public class SupplierBill : BuyingTransaction
{
    public SupplierBill() => Credited = true;

    public override TransactionType TransactionType => TransactionType.BL;
}

/// <summary>Debit Note (DN): reduces a supplier's payable.</summary>
public class DebitNote : BuyingTransaction
{
    public DebitNote() => Credited = false;

    public override TransactionType TransactionType => TransactionType.DN;
}

/// <summary>Supplier Payment (PY): cash paid to a supplier. Line items are bank accounts and may not carry VAT.</summary>
public class SupplierPayment : Transaction
{
    public SupplierPayment() => Credited = false;

    public override TransactionType TransactionType => TransactionType.PY;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType.PY, account, AccountType.Payable);

    protected internal override void ValidateLineItemAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, TransactionType.PY, account, AccountType.Bank);

    protected internal override void ValidateLineItem(LineItem lineItem, AccountingOptions options) =>
        Rules.RequireNoVat(options, TransactionType.PY, lineItem);
}

/// <summary>Contra Entry (CE): a transfer between bank accounts. Line items are bank accounts and may not carry VAT.</summary>
public class ContraEntry : Transaction
{
    public ContraEntry() => Credited = false;

    public override TransactionType TransactionType => TransactionType.CE;

    protected internal override void ValidateMainAccount(Account account, AccountingOptions options) =>
        Rules.RequireMain(options, TransactionType.CE, account, AccountType.Bank);

    protected internal override void ValidateLineItemAccount(Account account, AccountingOptions options) =>
        Rules.RequireLine(options, TransactionType.CE, account, AccountType.Bank);

    protected internal override void ValidateLineItem(LineItem lineItem, AccountingOptions options) =>
        Rules.RequireNoVat(options, TransactionType.CE, lineItem);
}

/// <summary>
/// Journal Entry (JN): any combination of accounts. A compound journal entry posts each line to its own side, needs a
/// main account amount, and cannot carry VAT.
/// </summary>
public class JournalEntry : Transaction
{
    public JournalEntry() => Credited = true;

    public override TransactionType TransactionType => TransactionType.JN;

    public override bool AddLineItem(LineItem lineItem)
    {
        if (Compound && lineItem.GetVats().Count > 0)
        {
            throw new MultipleVatError("Compound Journal Entries cannot have Vat");
        }

        return base.AddLineItem(lineItem);
    }

    protected internal override void ValidateBeforeSave(AccountingOptions options)
    {
        if (Compound && MainAccountAmount == 0)
        {
            throw new MissingMainAccountAmount();
        }
    }
}
