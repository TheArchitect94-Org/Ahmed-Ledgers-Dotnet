using System.ComponentModel.DataAnnotations.Schema;
using Accounting.Exceptions;

using Accounting.Interfaces;

namespace Accounting.Models;

/// <summary>One line of a transaction: an amount posted to an account, optionally with VAT.</summary>
public class LineItem : SegregatedModel, IRecyclable
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    public long? TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    public string? Narration { get; set; }

    /// <summary>Quantity, which multiplies <see cref="Amount"/>.</summary>
    public decimal Quantity { get; set; } = 1m;

    /// <summary>Unit amount in the transaction currency.</summary>
    public decimal Amount { get; set; }

    /// <summary>When true, <see cref="Amount"/> already includes VAT and the VAT is carved out of it.</summary>
    public bool VatInclusive { get; set; }

    /// <summary>Set by the transaction.</summary>
    public bool Credited { get; set; }

    /// <summary>When true, each VAT on this line is charged on the amount plus the VAT before it.</summary>
    public bool CompoundVat { get; set; }

    public ICollection<AppliedVat> AppliedVats { get; set; } = [];
    public ICollection<Ledger> Ledgers { get; set; } = [];

    [NotMapped] private readonly List<Vat> _addedVats = [];
    [NotMapped] private readonly HashSet<long> _removedVatIds = [];

    /// <summary>Stages a VAT on the line.</summary>
    public bool AddVat(Vat vat)
    {
        if (vat.Rate == 0 && CompoundVat)
        {
            throw new MultipleVatError("Zero rated taxes cannot be applied to a compound vat Line Item");
        }

        if (VatInclusive && CompoundVat)
        {
            throw new MultipleVatError("Vat inclusive Line Items cannot have compound Vat");
        }

        if (GetVats().Count > 0 && VatInclusive)
        {
            throw new MultipleVatError("Vat inclusive Line Items cannot have more than one Vat");
        }

        if (GetVats().Any(v => v.Id == vat.Id))
        {
            return false;
        }

        _removedVatIds.Remove(vat.Id);
        _addedVats.Add(vat);
        return true;
    }

    /// <summary>Stages the removal of a VAT from the line.</summary>
    public void RemoveVat(Vat vat)
    {
        _addedVats.RemoveAll(v => v.Id == vat.Id);
        _removedVatIds.Add(vat.Id);
    }

    /// <summary>The VATs on the line: those already applied.</summary>
    public IReadOnlyList<Vat> GetVats()
    {
        var vats = new List<Vat>();
        foreach (var applied in AppliedVats)
        {
            if (applied.Vat is { } vat && !_removedVatIds.Contains(vat.Id) && vats.All(v => v.Id != vat.Id))
            {
                vats.Add(vat);
            }
        }

        foreach (var vat in _addedVats)
        {
            if (vats.All(v => v.Id != vat.Id))
            {
                vats.Add(vat);
            }
        }

        return vats;
    }

    internal IReadOnlyList<Vat> StagedAdditions => _addedVats;
    internal IReadOnlySet<long> StagedRemovals => _removedVatIds;
    internal bool HasStagedVatChanges => _addedVats.Count > 0 || _removedVatIds.Count > 0;

    internal void ClearStagedVats()
    {
        _addedVats.Clear();
        _removedVatIds.Clear();
    }

    /// <summary>Total VAT charged on the line, from applied VATs.</summary>
    [NotMapped]
    public decimal VatTotal => AppliedVats.Sum(a => a.Amount);

    internal decimal EffectiveVatTotal => Data.VatCalculator.Compute(this, GetVats()).Sum(tax => tax.Amount);

    /// <summary>The line's amount times its quantity, before VAT.</summary>
    [NotMapped]
    public decimal NetAmount => Amount * Quantity;
}
