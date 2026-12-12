using System.ComponentModel.DataAnnotations.Schema;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Exceptions;


namespace Ahmed.Ledgers.Models;

/// <summary>An entry: a document that posts to the general ledger.</summary>
public class Entry : SegregatedModel
{
    /// <summary>Creates an entry of the kind.</summary>
    public Entry(EntryKind kind)
    {
        _entryKind = kind;
        _credited = EntryKindRegistry.For(kind).MainSide != Side.Debit;
    }

    private Entry()
    {
    }

    public long AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>The cost centre of the main account, required when the account's type is in <see cref="LedgerOptions.CostCentreRequiredFor"/>.</summary>
    public long? CostCentreId { get; set; }
    public CostCentre? CostCentre { get; set; }

    /// <summary>The party of the entry, required when the main account's type is in <see cref="LedgerOptions.PartyRequiredFor"/>.</summary>
    public long? PartyId { get; set; }
    public Party? Party { get; set; }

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

    /// <summary>Whether the main account is credited (true) or debited (false). The side of every kind but journal entries is fixed by the kind.</summary>
    public bool Credited
    {
        get => EntryKindRegistry.For(_entryKind).MainSide is { } side ? side == Side.Credit : _credited;
        set
        {
            if (EntryKindRegistry.For(_entryKind).MainSide is null)
            {
                _credited = value;
            }
        }
    }

    private bool _credited;

    private bool _compound;

    /// <summary>Compound journal entries post each line to its own side. Only the kinds that allow it can be compound.</summary>
    public bool Compound
    {
        get => _compound;
        set
        {
            if (value && !EntryKindRegistry.For(_entryKind).AllowsCompound)
            {
                throw new CompoundNotAllowed(_entryKind);
            }

            _compound = value;
        }
    }

    public decimal MainAccountAmount { get; set; }


    /// <summary>The entry kind. It is set by the constructor and stored as its code.</summary>
    public EntryKind EntryKind => _entryKind;

    private EntryKind _entryKind;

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
        if (EntryKindRegistry.For(_entryKind).AllowsCompound && Compound && entryLine.GetTaxes().Count > 0)
        {
            throw new MultipleTaxError("Compound Journal Entries cannot have Tax");
        }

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
