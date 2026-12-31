
namespace Ahmed.Ledgers.Models;

/// <summary>A reporting entity: the tenant that owns accounts, entries and postings.</summary>
public class Entity : SoftDeletableModel
{
    public string Name { get; set; } = "";
    public long? CurrencyId { get; set; }
    public Currency? Currency { get; set; }
    public long? ParentId { get; set; }
    public Entity? Parent { get; set; }

    public ICollection<Entity> Daughters { get; set; } = [];

    public int YearStart { get; set; } = 1;

    public bool MultiCurrency { get; set; }

    /// <summary>Whether balances may be dated after the start of their period.</summary>
    public bool MidYearBalances { get; set; }

    /// <summary>Locale of the entity.</summary>
    public string Locale { get; set; } = string.Empty;
}

/// <summary>A currency known to an entity.</summary>
public class Currency : SegregatedModel
{
    public string Name { get; set; } = "";

    /// <summary>ISO 4217 code, three characters.</summary>
    public string CurrencyCode { get; set; } = "";

    public ICollection<ExchangeRate> ExchangeRates { get; set; } = [];
}

/// <summary>An exchange rate of a currency against the entity's reporting currency, valid from a date.</summary>
public class ExchangeRate : SegregatedModel
{
    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }

    /// <summary>Units of reporting currency per unit of <see cref="CurrencyId"/>.</summary>
    public decimal Rate { get; set; } = 1m;
}

/// <summary>A grouping of accounts of one account type, for statement presentation.</summary>
public class Category : SegregatedModel
{
    public string Name { get; set; } = "";
    public Ahmed.Ledgers.AccountType CategoryType { get; set; }
    public ICollection<Account> Accounts { get; set; } = [];
}

/// <summary>A general ledger account.</summary>
public class Account : SegregatedModel
{
    /// <summary>The account types a purchase entry accepts for its lines.</summary>
    public static readonly IReadOnlyList<Ahmed.Ledgers.AccountType> Purchasables =
    [
        Ahmed.Ledgers.AccountType.OperatingExpense,
        Ahmed.Ledgers.AccountType.DirectExpense,
        Ahmed.Ledgers.AccountType.OverheadExpense,
        Ahmed.Ledgers.AccountType.OtherExpense,
        Ahmed.Ledgers.AccountType.NonCurrentAsset,
        Ahmed.Ledgers.AccountType.CurrentAsset,
        Ahmed.Ledgers.AccountType.Inventory,
    ];

    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public Ahmed.Ledgers.AccountType AccountType { get; set; }

    /// <summary>Account code, allocated from <see cref="Ahmed.Ledgers.LedgerOptions.AccountCodes"/> when not set.</summary>
    public int Code { get; set; }

    public long? CategoryId { get; set; }
    public Category? Category { get; set; }
    public long CurrencyId { get; set; }
    public Currency? Currency { get; set; }

    /// <summary>The account this one rolls up into. Its type and currency must match this account's.</summary>
    public long? ParentAccountId { get; set; }
    public Account? ParentAccount { get; set; }
    public ICollection<Account> ChildAccounts { get; set; } = [];
    public ICollection<Balance> Balances { get; set; } = [];
}

/// <summary>A cost centre: a tree of reporting segments that entries and lines can be tagged with.</summary>
public class CostCentre : SegregatedModel
{
    /// <summary>Unique among the non-deleted cost centres of the entity, ignoring case.</summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>Inactive cost centres are refused on new entries and lines.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>The cost centre this one rolls up into.</summary>
    public long? ParentCostCentreId { get; set; }
    public CostCentre? ParentCostCentre { get; set; }
    public ICollection<CostCentre> ChildCostCentres { get; set; } = [];
}

/// <summary>A tax rate.</summary>
public class Tax : SegregatedModel
{
    public string Name { get; set; } = "";

    public string Code { get; set; } = "";

    /// <summary>Percentage, for example 16 for 16%.</summary>
    public decimal Rate { get; set; }

    public long? AccountId { get; set; }
    public Account? Account { get; set; }
}

/// <summary>The tax amount applied to a line, one row per tax charged.</summary>
public class AppliedTax : LedgerModel
{
    public long TaxId { get; set; }
    public Tax? Tax { get; set; }
    public long LineId { get; set; }
    public EntryLine? Line { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>A record of a soft deleted model, so that it can be restored by its last recycler.</summary>
public class Tombstone : SegregatedModel
{
    /// <summary>The user that recycled the record.</summary>
    public string? UserId { get; set; }

    public long SubjectId { get; set; }

    /// <summary>The CLR name of the recycled model, e.g.</summary>
    public string SubjectType { get; set; } = "";
}
