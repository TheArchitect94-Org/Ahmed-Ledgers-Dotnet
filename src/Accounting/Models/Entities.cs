using Accounting.Interfaces;

namespace Accounting.Models;

/// <summary>A reporting entity: the tenant that owns accounts, transactions and ledgers.</summary>
public class Entity : SoftDeletableModel, IRecyclable
{
    public string Name { get; set; } = "";
    public long? CurrencyId { get; set; }
    public Currency? Currency { get; set; }
    public long? ParentId { get; set; }
    public Entity? Parent { get; set; }

    /// <summary>The entities whose parent this is (upstream's daughters).</summary>
    public ICollection<Entity> Daughters { get; set; } = [];

    /// <summary>First month of the financial year, 1 to 12 (upstream's year_start).</summary>
    public int YearStart { get; set; } = 1;

    public bool MultiCurrency { get; set; }

    /// <summary>Whether balances may be dated after the start of their reporting period.</summary>
    public bool MidYearBalances { get; set; }

    /// <summary>
    /// Locale of the entity. Must be one of <see cref="Accounting.AccountingOptions.Locales"/>. When it is left empty, the
    /// first configured locale is used when the entity is saved.
    /// </summary>
    public string Locale { get; set; } = string.Empty;
}

/// <summary>A currency known to an entity.</summary>
public class Currency : SegregatedModel, IRecyclable
{
    public string Name { get; set; } = "";

    /// <summary>ISO 4217 code, three characters.</summary>
    public string CurrencyCode { get; set; } = "";

    public ICollection<ExchangeRate> ExchangeRates { get; set; } = [];
}

/// <summary>An exchange rate of a currency against the entity's reporting currency, valid from a date.</summary>
public class ExchangeRate : SegregatedModel, IRecyclable
{
    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }

    /// <summary>Units of reporting currency per unit of <see cref="CurrencyId"/>. Defaults to 1.</summary>
    public decimal Rate { get; set; } = 1m;
}

/// <summary>A grouping of accounts of one account type, for statement presentation.</summary>
public class Category : SegregatedModel, IRecyclable
{
    public string Name { get; set; } = "";
    public Accounting.AccountType CategoryType { get; set; }
    public ICollection<Account> Accounts { get; set; } = [];
}

/// <summary>A general ledger account.</summary>
public class Account : SegregatedModel, IRecyclable
{
    /// <summary>
    /// The account types that a buying transaction (a cash purchase, supplier bill or debit note) may take as its line item
    /// accounts. Upstream's <c>Account::PURCHASABLES</c>.
    /// </summary>
    public static readonly IReadOnlyList<Accounting.AccountType> Purchasables =
    [
        Accounting.AccountType.OperatingExpense,
        Accounting.AccountType.DirectExpense,
        Accounting.AccountType.OverheadExpense,
        Accounting.AccountType.OtherExpense,
        Accounting.AccountType.NonCurrentAsset,
        Accounting.AccountType.CurrentAsset,
        Accounting.AccountType.Inventory,
    ];

    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Accounting.AccountType AccountType { get; set; }

    /// <summary>Account code, allocated from <see cref="Accounting.AccountingOptions.AccountCodes"/> when not set.</summary>
    public int Code { get; set; }

    public long? CategoryId { get; set; }
    public Category? Category { get; set; }
    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }
    public ICollection<Balance> Balances { get; set; } = [];
}

/// <summary>A tax (VAT) rate. Rates above zero post to a CONTROL account; zero-rated VAT has no account.</summary>
public class Vat : SegregatedModel, IRecyclable
{
    public string Name { get; set; } = "";

    /// <summary>One character tax code (as in upstream's <c>code</c> column).</summary>
    public string Code { get; set; } = "";

    /// <summary>Percentage, for example 16 for 16%.</summary>
    public decimal Rate { get; set; }

    public long? AccountId { get; set; }
    public Account? Account { get; set; }
}

/// <summary>The VAT amount applied to a line item, one row per VAT charged.</summary>
public class AppliedVat : AccountingModel
{
    public long VatId { get; set; }
    public Vat? Vat { get; set; }
    public long LineItemId { get; set; }
    public LineItem? LineItem { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>A record of a soft deleted model, so that it can be restored by its last recycler.</summary>
public class RecycledObject : SegregatedModel
{
    /// <summary>The user that recycled the record. Opaque to this library; supplied by the host application.</summary>
    public string? UserId { get; set; }

    public long RecyclableId { get; set; }

    /// <summary>The CLR name of the recycled model, e.g. <c>Accounting.Models.Account</c>.</summary>
    public string RecyclableType { get; set; } = "";
}
