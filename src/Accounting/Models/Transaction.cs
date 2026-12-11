using System.ComponentModel.DataAnnotations.Schema;
using Accounting.Exceptions;

using Accounting.Interfaces;

namespace Accounting.Models;

/// <summary>
/// A transaction: a document that posts to the general ledger. Concrete types live in <c>Accounting.Transactions</c>
/// (<c>ClientInvoice</c>, <c>CashSale</c>, <c>JournalEntry</c>, ...), which share one table through EF's
/// table-per-hierarchy mapping, discriminated by the transaction type code.
/// </summary>
public abstract class Transaction : SegregatedModel, IRecyclable, IClearable, IAssignable
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    public long ExchangeRateId { get; set; }
    public ExchangeRate? ExchangeRate { get; set; }

    public DateTime TransactionDate { get; set; } = DateTime.Now;

    /// <summary>The transaction date as a short date, for example <c>Dec 8, 2026</c>.</summary>
    [NotMapped]
    public string Date => TransactionDate.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Generated on save as the type code, the two digit period count, a slash and a four digit sequence (for example IN01/0001).</summary>
    public string TransactionNo { get; set; } = "";

    public string? Reference { get; set; }
    public string Narration { get; set; } = "";

    /// <summary>Whether the main account is credited (true) or debited (false).</summary>
    public bool Credited
    {
        get => _credited;
        set
        {
            // The entry side of most transaction types is fixed by the type, as it is upstream: a value given for them is ignored
            if (!_creditedFixed)
            {
                _credited = value;
            }
        }
    }

    private bool _credited = true;
    private bool _creditedFixed;

    /// <summary>Fixes the entry side of the transaction type. Only a journal entry can choose it.</summary>
    protected void FixCredited(bool credited)
    {
        _credited = credited;
        _creditedFixed = true;
    }

    /// <summary>Compound journal entries post each line item to its own side, with <see cref="MainAccountAmount"/> on the main account.</summary>
    public bool Compound { get; set; }

    public decimal MainAccountAmount { get; set; }

    public string? AttachmentType { get; set; }
    public long? AttachmentId { get; set; }

    /// <summary>The transaction type. Each concrete subclass returns its own type; it is stored as the discriminator.</summary>
    [NotMapped]
    public abstract TransactionType TransactionType { get; }

    public ICollection<LineItem> LineItems { get; set; } = [];
    public ICollection<Ledger> Ledgers { get; set; } = [];

    /// <summary>Assignments made by this transaction (it clears other transactions or balances).</summary>
    public ICollection<Assignment> Assignments { get; set; } = [];

    [NotMapped] private readonly List<LineItem> _stagedLineItems = [];
    [NotMapped] private readonly List<(long ClearedId, decimal Amount)> _staged = [];

    /// <summary>Line items staged on this transaction and not yet saved.</summary>
    [NotMapped]
    public IReadOnlyList<LineItem> StagedLineItems => _stagedLineItems;

    /// <summary>Clearances staged by <c>AddAssignedAsync</c> and not yet written by <c>ProcessAssignedAsync</c>.</summary>
    [NotMapped]
    public IReadOnlyList<(long ClearedId, decimal Amount)> Assigned => _staged;

    internal void StageClearance(long clearedId, decimal amount)
    {
        var index = _staged.FindIndex(a => a.ClearedId == clearedId);
        if (index >= 0)
        {
            _staged[index] = (clearedId, amount);
        }
        else
        {
            _staged.Add((clearedId, amount));
        }
    }

    internal void ClearStagedClearances() => _staged.Clear();

    /// <summary>Adds a line item to the transaction. It is validated and saved when the transaction is saved or posted.</summary>
    /// <returns>False if the line item was already staged or attached.</returns>
    public virtual bool AddLineItem(LineItem lineItem)
    {
        if (!Compound)
        {
            lineItem.Credited = !Credited;
        }

        if (_stagedLineItems.Contains(lineItem) || LineItems.Contains(lineItem))
        {
            return false;
        }

        _stagedLineItems.Add(lineItem);
        return true;
    }

    /// <summary>
    /// Removes a line item from the transaction. A line item of a posted transaction cannot be removed. Saved line items are
    /// detached and saved; staged ones are dropped. The line's <see cref="LineItem.Ledgers"/> must be loaded for the posted check;
    /// <see cref="Services.LineItems.RemoveLineItemAsync"/> reads them from the database when they are not.
    /// </summary>
    public virtual void RemoveLineItem(LineItem lineItem)
    {
        if (lineItem.Ledgers.Count > 0)
        {
            throw new PostedTransaction("remove LineItems from");
        }

        _stagedLineItems.Remove(lineItem);
        if (LineItems.Contains(lineItem))
        {
            LineItems.Remove(lineItem);
            lineItem.TransactionId = null;
            lineItem.Transaction = null;
        }
    }

    /// <summary>Line items: staged ones followed by saved ones.</summary>
    public IReadOnlyList<LineItem> GetLineItems()
    {
        var items = new List<LineItem>(LineItems);
        foreach (var staged in _stagedLineItems)
        {
            if (!items.Contains(staged))
            {
                items.Add(staged);
            }
        }

        return items;
    }

    internal void MoveStagedLineItemsToNavigation()
    {
        foreach (var item in _stagedLineItems)
        {
            if (!LineItems.Contains(item))
            {
                LineItems.Add(item);
            }
        }

        _stagedLineItems.Clear();
    }

    /// <summary>Validates that the main account of this transaction has an acceptable type. Overridden by subtypes.</summary>
    protected internal virtual void ValidateMainAccount(Account account, AccountingOptions options)
    {
    }

    /// <summary>Validates that a line item's account has an acceptable type. Overridden by subtypes.</summary>
    protected internal virtual void ValidateLineItemAccount(Account account, AccountingOptions options)
    {
    }

    /// <summary>Validates a line item. Overridden by subtypes.</summary>
    protected internal virtual void ValidateLineItem(LineItem lineItem, AccountingOptions options)
    {
    }

    /// <summary>Checks made before the transaction is saved, after the common checks. Overridden by subtypes.</summary>
    protected internal virtual void ValidateBeforeSave(AccountingOptions options)
    {
    }

    /// <summary>
    /// Compound entries of this transaction: the main account on the transaction's side, and each line item on its own side.
    /// </summary>
    public (List<(long AccountId, decimal Amount)> Credit, List<(long AccountId, decimal Amount)> Debit) GetCompoundEntries()
    {
        var credit = new List<(long, decimal)>();
        var debit = new List<(long, decimal)>();
        (Credited ? credit : debit).Add((AccountId, MainAccountAmount));
        foreach (var item in GetLineItems())
        {
            (item.Credited ? credit : debit).Add((item.AccountId, item.NetAmount));
        }

        return (credit, debit);
    }
}
