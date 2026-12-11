using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Services;

public static class LineItems
{
    /// <summary>Adds a line item to a transaction after checking it.</summary>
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

    /// <summary>Removes a line item from a transaction.</summary>
    public static async Task RemoveLineItemAsync(this AccountingDbContext db, Transaction transaction, LineItem lineItem, CancellationToken ct = default)
    {
        if (lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction("remove LineItems from");
        }

        transaction.RemoveLineItem(lineItem);
    }

    /// <summary>Stages the removal of a VAT from a line item.</summary>
    public static async Task RemoveVatAsync(this AccountingDbContext db, LineItem lineItem, Vat vat, CancellationToken ct = default)
    {
        if (lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction("remove Vat from");
        }

        lineItem.RemoveVat(vat);
    }

    /// <summary>Adds a VAT to a line item.</summary>
    public static async Task<bool> AddVatAsync(this AccountingDbContext db, LineItem lineItem, Vat vat, CancellationToken ct = default)
    {
        if (lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction("add Vat to");
        }

        return lineItem.AddVat(vat);
    }
}
