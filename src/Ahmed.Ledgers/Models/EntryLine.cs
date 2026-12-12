using System.ComponentModel.DataAnnotations.Schema;
using Ahmed.Ledgers.Exceptions;


namespace Ahmed.Ledgers.Models;

/// <summary>One line of an entry: an amount posted to an account, optionally with tax.</summary>
public class EntryLine : SegregatedModel
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    public long? EntryId { get; set; }
    public Entry? Entry { get; set; }

    /// <summary>The cost centre of the line's account, required when the account's type is in <see cref="LedgerOptions.CostCentreRequiredFor"/>.</summary>
    public long? CostCentreId { get; set; }
    public CostCentre? CostCentre { get; set; }

    public string? Narration { get; set; }

    /// <summary>Quantity, which multiplies <see cref="Amount"/>.</summary>
    public decimal Quantity { get; set; } = 1m;

    /// <summary>Unit amount in the entry currency.</summary>
    public decimal Amount { get; set; }

    /// <summary>When true, <see cref="Amount"/> already includes tax and the tax is carved out of it.</summary>
    public bool TaxInclusive { get; set; }

    /// <summary>Set by the entry.</summary>
    public bool Credited { get; set; }

    /// <summary>When true, each tax on this line is charged on the amount plus the tax before it.</summary>
    public bool CompoundTax { get; set; }

    public ICollection<AppliedTax> AppliedTaxes { get; set; } = [];
    public ICollection<Posting> Postings { get; set; } = [];

    [NotMapped] private readonly List<Tax> _addedTaxes = [];
    [NotMapped] private readonly HashSet<long> _removedTaxIds = [];

    /// <summary>Stages a tax on the line.</summary>
    public bool AddTax(Tax tax)
    {
        if (tax.Rate == 0 && CompoundTax)
        {
            throw new MultipleTaxError("Zero rated taxes cannot be applied to a compound tax Line");
        }

        if (TaxInclusive && CompoundTax)
        {
            throw new MultipleTaxError("Tax inclusive Lines cannot have compound Tax");
        }

        if (GetTaxes().Count > 0 && TaxInclusive)
        {
            throw new MultipleTaxError("Tax inclusive Lines cannot have more than one Tax");
        }

        if (GetTaxes().Any(v => v.Id == tax.Id))
        {
            return false;
        }

        _removedTaxIds.Remove(tax.Id);
        _addedTaxes.Add(tax);
        return true;
    }

    /// <summary>Stages the removal of a tax from the line.</summary>
    public void RemoveTax(Tax tax)
    {
        _addedTaxes.RemoveAll(v => v.Id == tax.Id);
        _removedTaxIds.Add(tax.Id);
    }

    /// <summary>The taxes on the line: those already applied.</summary>
    public IReadOnlyList<Tax> GetTaxes()
    {
        var taxes = new List<Tax>();
        foreach (var applied in AppliedTaxes)
        {
            if (applied.Tax is { } tax && !_removedTaxIds.Contains(tax.Id) && taxes.All(v => v.Id != tax.Id))
            {
                taxes.Add(tax);
            }
        }

        foreach (var tax in _addedTaxes)
        {
            if (taxes.All(v => v.Id != tax.Id))
            {
                taxes.Add(tax);
            }
        }

        return taxes;
    }

    internal IReadOnlyList<Tax> StagedAdditions => _addedTaxes;
    internal IReadOnlySet<long> StagedRemovals => _removedTaxIds;
    internal bool HasStagedTaxChanges => _addedTaxes.Count > 0 || _removedTaxIds.Count > 0;

    internal void ClearStagedTaxes()
    {
        _addedTaxes.Clear();
        _removedTaxIds.Clear();
    }

    /// <summary>Total tax charged on the line, from applied taxes.</summary>
    [NotMapped]
    public decimal TaxTotal => AppliedTaxes.Sum(a => a.Amount);

    internal decimal EffectiveTaxTotal => Data.TaxCalculator.Compute(this, GetTaxes()).Sum(tax => tax.Amount);

    /// <summary>The line's amount times its quantity, before tax.</summary>
    [NotMapped]
    public decimal NetAmount => Amount * Quantity;
}
