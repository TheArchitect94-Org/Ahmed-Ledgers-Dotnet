using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Services;

/// <summary>
/// Adds line items and VATs with the checks that upstream makes when they are added, rather than when the transaction is
/// saved. These are the C# forms of upstream's <c>Transaction::addLineItem</c> and <c>LineItem::addVat</c>. The exceptions
/// are the pipeline's save-time ones. The order follows upstream's <c>addLineItem</c>, where the transaction type's account
/// rule runs first; the pipeline's save-time order is unchanged.
/// </summary>
public static class LineItems
{
    /// <summary>
    /// Adds a line item to a transaction after checking it. The account must exist, and the transaction's type must accept it
    /// (<c>LineItemAccount</c>, and for receipts, payments and contra entries, no VAT charge). If the account type is single currency its currency must be the transaction's. The transaction
    /// must not be posted, and the account must not be the transaction's main account. The transaction's currency defaults to
    /// its main account's, as it does on save; a check that cannot run because the currency is still unknown is left to save.
    /// Returns false if the line is already on the transaction. Nothing is staged when a check fails.
    /// </summary>
    public static async Task<bool> AddLineItemAsync(this AccountingDbContext db, Transaction transaction, LineItem item, CancellationToken ct = default)
    {
        var options = db.AccountingOptions;
        var account = item.Account is { } loaded && loaded.Id == item.AccountId && item.AccountId != 0
            ? loaded
            : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == item.AccountId, ct)
              ?? throw new MissingAccount(Rules.TypeLabel(options, transaction.TransactionType) + " LineItem");

        transaction.ValidateLineItemAccount(account, options);
        transaction.ValidateLineItem(item, options);

        var currencyId = transaction.CurrencyId;
        if (currencyId == 0 && transaction.AccountId != 0)
        {
            var mainAccount = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == transaction.AccountId, ct);
            currencyId = mainAccount?.CurrencyId ?? 0;
        }

        if (options.SingleCurrency.Contains(account.AccountType) && currencyId != 0 && account.CurrencyId != currencyId)
        {
            throw new InvalidCurrency("Transaction", Labels.Account(options, account, true));
        }

        if (transaction.Id != 0 && await db.IsPostedAsync(transaction.Id, ct))
        {
            throw new PostedTransaction("add LineItem to");
        }

        if (item.AccountId == transaction.AccountId)
        {
            throw new RedundantTransaction();
        }

        return transaction.AddLineItem(item);
    }

    /// <summary>
    /// Removes a line item from a transaction. A line that is already posted (it has ledger rows in the database) is refused at
    /// the call, whether or not the line's <see cref="LineItem.Ledgers"/> are loaded, as upstream's <c>removeLineItem</c> does.
    /// </summary>
    public static async Task RemoveLineItemAsync(this AccountingDbContext db, Transaction transaction, LineItem lineItem, CancellationToken ct = default)
    {
        if (lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction("remove LineItems from");
        }

        transaction.RemoveLineItem(lineItem);
    }

    /// <summary>
    /// Stages the removal of a VAT from a line item. A line that is already posted (it has ledger rows) refuses the change at
    /// the call, as upstream's <c>LineItem::removeVat</c> does.
    /// </summary>
    public static async Task RemoveVatAsync(this AccountingDbContext db, LineItem lineItem, Vat vat, CancellationToken ct = default)
    {
        if (lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction("remove Vat from");
        }

        lineItem.RemoveVat(vat);
    }

    /// <summary>
    /// Adds a VAT to a line item. A line that is already posted (it has ledger rows) refuses the change at the call, as upstream's
    /// <c>LineItem::addVat</c> does. The VAT rules of <see cref="LineItem.AddVat"/> then apply. Returns false if the VAT is
    /// already on the line.
    /// </summary>
    public static async Task<bool> AddVatAsync(this AccountingDbContext db, LineItem lineItem, Vat vat, CancellationToken ct = default)
    {
        if (lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction("add Vat to");
        }

        return lineItem.AddVat(vat);
    }
}
