using System.ComponentModel.DataAnnotations.Schema;

namespace Ahmed.Ledgers.Models;

/// <summary>One posting row: an amount on <see cref="PostAccountId"/>.</summary>
public class Posting : SegregatedModel
{
    public long EntryId { get; set; }
    public Entry? Entry { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    public DateTime PostingDate { get; set; }

    public long? LineId { get; set; }
    public EntryLine? Line { get; set; }

    public long? TaxId { get; set; }
    public Tax? Tax { get; set; }

    /// <summary>The cost centre of the side that <see cref="PostAccountId"/> belongs to, when it has one.</summary>
    public long? CostCentreId { get; set; }
    public CostCentre? CostCentre { get; set; }

    /// <summary>The party of the entry the row belongs to.</summary>
    public long? PartyId { get; set; }
    public Party? Party { get; set; }

    public long PostAccountId { get; set; }
    public Account? PostAccount { get; set; }

    public long CounterAccountId { get; set; }
    public Account? CounterAccount { get; set; }

    public Side Side { get; set; }

    /// <summary>Amount in the reporting currency: the foreign amount times <see cref="Rate"/>.</summary>
    public decimal Amount { get; set; }

    /// <summary>The exchange rate used for the row.</summary>
    public decimal Rate { get; set; } = 1m;

    /// <summary>Integrity hash of this row, chained to the previous row.</summary>
    public string? Hash { get; set; }
}

/// <summary>A settlement: part of a receivable or payable.</summary>
public class Settlement : SegregatedModel
{
    /// <summary>The entry kinds that can be cleared by a settlement.</summary>
    public static readonly IReadOnlyList<EntryKind> Clearables = [EntryKind.Invoice, EntryKind.Bill, EntryKind.Journal];

    /// <summary>The entry kinds that can settle (clear) a receivable or payable.</summary>
    public static readonly IReadOnlyList<EntryKind> Settleables =
        [EntryKind.Receipt, EntryKind.Payment, EntryKind.CreditNote, EntryKind.DebitNote, EntryKind.Journal];

    public long EntryId { get; set; }
    public Entry? Entry { get; set; }

    /// <summary>Id of the cleared <see cref="Entry"/> or <see cref="Balance"/>.</summary>
    public long TargetId { get; set; }

    /// <summary><see cref="SettlementTarget.Entry"/> or <see cref="SettlementTarget.Balance"/>.</summary>
    public string TargetType { get; set; } = SettlementTarget.Entry;

    public DateTime SettlementDate { get; set; }

    /// <summary>Account for exchange rate differences, required when the two rates differ.</summary>
    public long? ForexAccountId { get; set; }
    public Account? ForexAccount { get; set; }

    public decimal Amount { get; set; }
}

/// <summary>An opening balance of an account in a period.</summary>
public class Balance : SegregatedModel
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    public long ExchangeRateId { get; set; }
    public ExchangeRate? ExchangeRate { get; set; }

    public long PeriodId { get; set; }
    public Period? Period { get; set; }

    public string Number { get; set; } = "";
    public string? Reference { get; set; }
    public DateTime EntryDate { get; set; } = DateTime.Now;

    /// <summary>Balances are posted as journal entries (JN) by default.</summary>
    public EntryKind EntryKind { get; set; } = EntryKind.Journal;

    public Side BalanceType { get; set; } = Side.Debit;

    [NotMapped]
    public bool IsCredited => BalanceType == Side.Credit;

    [NotMapped]
    public string TargetType => SettlementTarget.Balance;

    /// <summary>The balance.</summary>
    public decimal BalanceValue { get; set; }

    /// <summary>The balance in its own currency: the stored reporting amount divided by the rate.</summary>
    [NotMapped]
    public decimal Amount => ExchangeRate is { } rate
        ? (rate.Rate == 0 ? BalanceValue : BalanceValue / rate.Rate)
        : throw new InvalidOperationException("The ExchangeRate of the Balance must be loaded to read its Amount.");
}

/// <summary>A period (financial year) of an entity, labelled by the calendar year it starts in.</summary>
public class Period : SegregatedModel
{
    public int PeriodCount { get; set; }
    public int CalendarYear { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;

    public ICollection<PeriodRate> PeriodRates { get; set; } = [];
    public ICollection<Translation> Translations { get; set; } = [];
}

/// <summary>The closing exchange rate of a currency in a period (used for forex translation).</summary>
public class PeriodRate : SegregatedModel
{
    public long PeriodId { get; set; }
    public Period? Period { get; set; }

    public long ExchangeRateId { get; set; }
    public ExchangeRate? ExchangeRate { get; set; }
}

/// <summary>A forex translation entry created for a period.</summary>
public class Translation : SegregatedModel
{
    public long PeriodId { get; set; }
    public Period? Period { get; set; }

    public long EntryId { get; set; }
    public Entry? Entry { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }
}
