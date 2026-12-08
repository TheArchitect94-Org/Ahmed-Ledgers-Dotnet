using System.ComponentModel.DataAnnotations.Schema;
using Accounting.Interfaces;

namespace Accounting.Models;

/// <summary>
/// One ledger row: an amount on <see cref="PostAccountId"/> (entry <see cref="EntryType"/>) with the counter entry on
/// <see cref="FolioAccountId"/>. Balances sum the rows by post account. Rows are hash chained for integrity.
/// </summary>
public class Ledger : SegregatedModel
{
    public long TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    public DateTime PostingDate { get; set; }

    public long? LineItemId { get; set; }
    public LineItem? LineItem { get; set; }

    public long? VatId { get; set; }
    public Vat? Vat { get; set; }

    public long PostAccountId { get; set; }
    public Account? PostAccount { get; set; }

    public long FolioAccountId { get; set; }
    public Account? FolioAccount { get; set; }

    public EntryType EntryType { get; set; }

    /// <summary>Amount in the reporting currency: the foreign amount times <see cref="Rate"/>.</summary>
    public decimal Amount { get; set; }

    /// <summary>The exchange rate used for the row. Defaults to 1.</summary>
    public decimal Rate { get; set; } = 1m;

    /// <summary>Integrity hash of this row, chained to the previous row.</summary>
    public string? Hash { get; set; }
}

/// <summary>
/// An assignment: part of a receivable or payable (<see cref="ClearedId"/> of <see cref="ClearedType"/>) cleared by a
/// receipt, payment or note (<see cref="TransactionId"/>).
/// </summary>
public class Assignment : SegregatedModel
{
    /// <summary>
    /// The transaction types that can be cleared by an assignment: client invoices, supplier bills and journal entries.
    /// Upstream's <c>Assignment::CLEARABLES</c>.
    /// </summary>
    public static readonly IReadOnlyList<TransactionType> Clearables = [TransactionType.IN, TransactionType.BL, TransactionType.JN];

    /// <summary>
    /// The transaction types that can assign (clear) a receivable or payable: receipts, payments, credit and debit notes and
    /// journal entries. Upstream's <c>Assignment::ASSIGNABLES</c>.
    /// </summary>
    public static readonly IReadOnlyList<TransactionType> Assignables =
        [TransactionType.RC, TransactionType.PY, TransactionType.CN, TransactionType.DN, TransactionType.JN];

    public long TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    /// <summary>Id of the cleared <see cref="Transaction"/> or <see cref="Balance"/>.</summary>
    public long ClearedId { get; set; }

    /// <summary><see cref="ClearableType.Transaction"/> or <see cref="ClearableType.Balance"/>.</summary>
    public string ClearedType { get; set; } = ClearableType.Transaction;

    public DateTime AssignmentDate { get; set; }

    /// <summary>Account for exchange rate differences, required when the two rates differ.</summary>
    public long? ForexAccountId { get; set; }
    public Account? ForexAccount { get; set; }

    public decimal Amount { get; set; }
}

/// <summary>An opening balance of an account in a reporting period. Stored in the reporting currency.</summary>
public class Balance : SegregatedModel, IRecyclable, IClearable
{
    public long AccountId { get; set; }
    public Account? Account { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    public long ExchangeRateId { get; set; }
    public ExchangeRate? ExchangeRate { get; set; }

    public long ReportingPeriodId { get; set; }
    public ReportingPeriod? ReportingPeriod { get; set; }

    public string TransactionNo { get; set; } = "";
    public string? Reference { get; set; }
    public DateTime TransactionDate { get; set; } = DateTime.Now;

    /// <summary>Balances are posted as journal entries (JN) by default. Only IN, BL and JN may be cleared.</summary>
    public TransactionType TransactionType { get; set; } = TransactionType.JN;

    public EntryType BalanceType { get; set; } = EntryType.Debit;

    /// <summary>Whether this is a credit balance (upstream's <c>is_credited</c>).</summary>
    [NotMapped]
    public bool IsCredited => BalanceType == EntryType.Credit;

    /// <summary>The record type a balance is cleared as: <see cref="ClearableType.Balance"/> (upstream's <c>cleared_type</c>).</summary>
    [NotMapped]
    public string ClearedType => ClearableType.Balance;

    /// <summary>
    /// The balance. Set it in <see cref="CurrencyId"/> before saving; it is converted to the reporting currency
    /// (multiplied by <see cref="ExchangeRate"/>) when saved, and stored in that form.
    /// </summary>
    public decimal BalanceValue { get; set; }

    /// <summary>
    /// The balance in its own currency: the stored reporting amount divided by the rate. <see cref="ExchangeRate"/> must be
    /// loaded to read it. Without it the amount cannot be converted, so the accessor throws rather than return the wrong amount.
    /// </summary>
    [NotMapped]
    public decimal Amount => ExchangeRate is { } rate
        ? (rate.Rate == 0 ? BalanceValue : BalanceValue / rate.Rate)
        : throw new InvalidOperationException("The ExchangeRate of the Balance must be loaded to read its Amount.");
}

/// <summary>A reporting period (financial year) of an entity, labelled by the calendar year it starts in.</summary>
public class ReportingPeriod : SegregatedModel, IRecyclable
{
    public int PeriodCount { get; set; }
    public int CalendarYear { get; set; }
    public PeriodStatus Status { get; set; } = PeriodStatus.Open;

    public ICollection<ClosingRate> ClosingRates { get; set; } = [];
    public ICollection<ClosingTransaction> ClosingTransactions { get; set; } = [];
}

/// <summary>The closing exchange rate of a currency in a reporting period (used for forex translation).</summary>
public class ClosingRate : SegregatedModel, IRecyclable
{
    public long ReportingPeriodId { get; set; }
    public ReportingPeriod? ReportingPeriod { get; set; }

    public long ExchangeRateId { get; set; }
    public ExchangeRate? ExchangeRate { get; set; }
}

/// <summary>A forex translation transaction created for a reporting period.</summary>
public class ClosingTransaction : SegregatedModel, IRecyclable
{
    public long ReportingPeriodId { get; set; }
    public ReportingPeriod? ReportingPeriod { get; set; }

    public long TransactionId { get; set; }
    public Transaction? Transaction { get; set; }

    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }
}
