using System.ComponentModel.DataAnnotations.Schema;
using Accounting.Exceptions;


namespace Accounting.Models;

/// <summary>An entry: a document that posts to the general ledger.</summary>
public abstract class Entry : SegregatedModel
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>The cost centre of the main account, required when the account's type is in <see cref="AccountingOptions.CostCentreRequiredFor"/>.</summary>
    public long? CostCentreId { get; set; }
    public CostCentre? CostCentre { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    public long ExchangeRateId { get; set; }
    public ExchangeRate? ExchangeRate { get; set; }

    public DateTime EntryDate { get; set; } = DateTime.Now;

    /// <summary>The entry date as a short date, for example <c>Dec 8, 2026</c>.</summary>
    [NotMapped]
    public string Date => EntryDate.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Set on save as the kind code, the two digit period count, a slash and a four digit sequence.</summary>
    public string Number { get; set; } = "";

    public string? Reference { get; set; }
    public string Narration { get; set; } = "";

    /// <summary>Whether the main account is credited (true) or debited (false).</summary>
    public bool Credited
    {
        get => _credited;
        set
        {
            if (!_creditedFixed)
            {
                _credited = value;
            }
        }
    }

    private bool _credited = true;
    private bool _creditedFixed;

    /// <summary>Fixes the entry side of the entry kind.</summary>
    protected void FixCredited(bool credited)
    {
        _credited = credited;
        _creditedFixed = true;
    }

    /// <summary>Compound journal entries post each line to its own side.</summary>
    public bool Compound { get; set; }

    public decimal MainAccountAmount { get; set; }


    /// <summary>The entry kind.</summary>
    [NotMapped]
    public abstract EntryKind EntryKind { get; }

    public ICollection<EntryLine> Lines { get; set; } = [];
    public ICollection<Posting> Postings { get; set; } = [];

    /// <summary>Source documents linked to the entry. An entry may have none or many.</summary>
    public ICollection<EntryDocument> Documents { get; set; } = [];

    /// <summary>Settlements made by this entry (it clears other entries or balances).</summary>
    public ICollection<Settlement> Settlements { get; set; } = [];

    [NotMapped] private readonly List<EntryLine> _stagedLines = [];
    [NotMapped] private readonly List<(long TargetId, decimal Amount)> _staged = [];

    /// <summary>Lines staged on this entry and not yet saved.</summary>
    [NotMapped]
    public IReadOnlyList<EntryLine> StagedLines => _stagedLines;

    /// <summary>Clearances staged by <c>AddSettledAsync</c> and not yet written by <c>ProcessSettledAsync</c>.</summary>
    [NotMapped]
    public IReadOnlyList<(long TargetId, decimal Amount)> Settled => _staged;

    internal void StageClearance(long targetId, decimal amount)
    {
        var index = _staged.FindIndex(a => a.TargetId == targetId);
        if (index >= 0)
        {
            _staged[index] = (targetId, amount);
        }
        else
        {
            _staged.Add((targetId, amount));
        }
    }

    internal void ClearStagedClearances() => _staged.Clear();

    /// <summary>Adds a line to the entry.</summary>
    public virtual bool AddLine(EntryLine entryLine)
    {
        if (!Compound)
        {
            entryLine.Credited = !Credited;
        }

        if (_stagedLines.Contains(entryLine) || Lines.Contains(entryLine))
        {
            return false;
        }

        _stagedLines.Add(entryLine);
        return true;
    }

    /// <summary>Removes a line from the entry.</summary>
    public virtual void RemoveLine(EntryLine entryLine)
    {
        if (entryLine.Postings.Count > 0)
        {
            throw new PostedEntry("remove Lines from");
        }

        _stagedLines.Remove(entryLine);
        if (Lines.Contains(entryLine))
        {
            Lines.Remove(entryLine);
            entryLine.EntryId = null;
            entryLine.Entry = null;
        }
    }

    /// <summary>Lines: staged ones followed by saved ones.</summary>
    public IReadOnlyList<EntryLine> GetLines()
    {
        var items = new List<EntryLine>(Lines);
        foreach (var staged in _stagedLines)
        {
            if (!items.Contains(staged))
            {
                items.Add(staged);
            }
        }

        return items;
    }

    internal void MoveStagedLinesToNavigation()
    {
        foreach (var item in _stagedLines)
        {
            if (!Lines.Contains(item))
            {
                Lines.Add(item);
            }
        }

        _stagedLines.Clear();
    }

    protected internal virtual void ValidateMainAccount(Account account, AccountingOptions options)
    {
    }

    protected internal virtual void ValidateLineAccount(Account account, AccountingOptions options)
    {
    }

    protected internal virtual void ValidateLine(EntryLine entryLine, AccountingOptions options)
    {
    }

    protected internal virtual void ValidateBeforeSave(AccountingOptions options)
    {
    }

    /// <summary>Compound entries of this entry.</summary>
    public (List<(long AccountId, decimal Amount)> Credit, List<(long AccountId, decimal Amount)> Debit) GetCompoundEntries()
    {
        var (credit, debit) = CompoundSides();
        return (credit.Select(c => (c.AccountId, c.Amount)).ToList(), debit.Select(d => (d.AccountId, d.Amount)).ToList());
    }

    /// <summary>Compound entries of this entry, with the cost centre of each account.</summary>
    internal (List<(long AccountId, long? CostCentreId, decimal Amount)> Credit, List<(long AccountId, long? CostCentreId, decimal Amount)> Debit)
        CompoundSides()
    {
        var credit = new List<(long, long?, decimal)>();
        var debit = new List<(long, long?, decimal)>();
        (Credited ? credit : debit).Add((AccountId, CostCentreId, MainAccountAmount));
        foreach (var item in GetLines())
        {
            (item.Credited ? credit : debit).Add((item.AccountId, item.CostCentreId, item.NetAmount));
        }

        return (credit, debit);
    }
}
