namespace Accounting.Exceptions;

/// <summary>Base class of every error raised by the accounting library.</summary>
public abstract class AccountingException : Exception
{
    /// <summary>The message is the text, followed by the detail when there is one.</summary>
    protected AccountingException(string text, string? detail) : base(detail is null ? text : text + " " + detail) { }
}

/// <summary>An entry other than a journal entry was saved to an adjusting period.</summary>
public sealed class AdjustingPeriod(string journalEntryLabel, string? message = null) : AccountingException(
    "Only " + journalEntryLabel + " Entries can be posted to a period whose status is ADJUSTING", message);

public sealed class ClosedPeriod(int year, string? message = null) : AccountingException(
    "Entry cannot be saved because the Period for " + year + " is closed", message);

public sealed class DuplicateCostCentreCode(string code, string? message = null) : AccountingException(
    "A Cost Centre with the code " + code + " already exists", message);

public sealed class DuplicatePeriodRate(string currencyCode, int year, string? message = null) : AccountingException(
    "A Period Rate already exists for " + currencyCode + " for " + year, message);

public sealed class EntityMismatch(string entityName, string? message = null) : AccountingException(
    "Entity '" + entityName + "' is not the Entity of the logged in User", message);

public sealed class HangingClearances(string? message = null) : AccountingException(
    "Entry cannot be deleted because it has been used to to Clear other Entries", message);

/// <summary>An account with child accounts cannot be deleted.</summary>
public sealed class HangingChildAccounts(string? message = null) : AccountingException(
    "Account cannot be deleted because it has child Accounts", message);

public sealed class HangingEntries(string? message = null) : AccountingException(
    "Account cannot be deleted because it has existing Entries/Balances in the current Period", message);

/// <summary>An account that has child accounts is a group, and cannot be used in an entry or balance.</summary>
public sealed class GroupAccount(string accountLabel, string? message = null) : AccountingException(
    accountLabel + " is a group account with child accounts and cannot be used in an entry or balance", message);

public sealed class InsufficientBalance(string entryKind, decimal amount, string clearedType, string? message = null) : AccountingException(
    entryKind + " Entry does not have sufficient balance to clear " + amount + " of the " + clearedType, message);

/// <summary>An account would be its own ancestor through its parent chain.</summary>
public sealed class AccountCycle(string accountLabel, string? message = null) : AccountingException(
    accountLabel + " cannot be its own ancestor", message);

/// <summary>An account's parent does not satisfy the parent rules, such as sharing the account's type and currency.</summary>
public sealed class InvalidParentAccount(string reason, string? message = null) : AccountingException(
    "Parent Account " + reason, message);

public sealed class InvalidAccountClassBalance(string? message = null) : AccountingException(
    "Income Statement Accounts cannot have Opening Balances", message);

/// <summary>An account is not of the type that is required.</summary>
public sealed class InvalidAccountType : AccountingException
{
    /// <summary>The account must be of one type.</summary>
    public InvalidAccountType(string accountName, string accountTypeLabel, string? message = null)
        : base(accountName + " Account must be of Type " + accountTypeLabel, message)
    {
    }

    /// <summary>The account must be one of several types.</summary>
    public InvalidAccountType(string accountName, IEnumerable<string> accountTypeLabels, string? message = null)
        : base(accountName + " Account Type must be one of: " + string.Join(", ", accountTypeLabels), message)
    {
    }
}

public sealed class InvalidBalanceDate(string? message = null) : AccountingException(
    "Entry date must be earlier than the first day of the Balance's Period", message);

public sealed class InvalidBalanceEntry(string entryCodes, string? message = null) : AccountingException(
    "Opening Balance Entry must be one of: " + entryCodes, message);

public sealed class InvalidBalanceType(string balanceTypeLabels, string? message = null) : AccountingException(
    "Opening Balance Type must be one of: " + balanceTypeLabels, message);

public sealed class InvalidCategoryType(string accountTypeLabel, string categoryTypeLabel, string? message = null) : AccountingException(
    "Cannot assign " + accountTypeLabel + " Account to " + categoryTypeLabel + " Category", message);

public sealed class InvalidClearanceAccount(string? message = null) : AccountingException(
    "Settlement and Clearance Main Account must be the same", message);

public sealed class InvalidClearanceCurrency(string? message = null) : AccountingException(
    "Settlement and Clearance Currency must be the same", message);

public sealed class InvalidClearanceEntry(string? message = null) : AccountingException(
    "Entry increases the Main Account outstanding balance instead of reducing it", message);

public sealed class InvalidCurrency(string changeType, string accountName, string? message = null) : AccountingException(
    changeType + " Currency must be the same as the " + accountName + " Account Currency", message);

public sealed class InvalidPeriodStatus(string adjustingLabel, string? message = null) : AccountingException(
    "Period must have " + adjustingLabel + " status to translate foreign balances", message);

public sealed class InvalidEntry(string? message = null) : AccountingException(
    "Compound Journal Entries can be neither Settled nor Cleared", message);

public sealed class InvalidEntryDate(string? message = null) : AccountingException(
    "Entry date cannot be at the beginning of the first day of the Period. Use a Balance object instead", message);

public sealed class InvalidEntryKind(string? message = null) : AccountingException(
    "Entry Kind cannot be edited", message);

public sealed class LineAccount(string entryKind, string accountTypeLabels, string? message = null) : AccountingException(
    entryKind + " Line Account must be of type " + accountTypeLabels, message);

public sealed class MainAccount(string entryKind, string accountTypeLabel, string? message = null) : AccountingException(
    entryKind + " Main Account must be of type " + accountTypeLabel, message);

public sealed class MissingAccount(string statementType, string? message = null) : AccountingException(
    statementType + " Entries require an Account", message);

public sealed class MissingAccountType(string? message = null) : AccountingException(
    "Account type is Required", message);

public sealed class MissingPeriodRate(string currencyCode, string? message = null) : AccountingException(
    "Period Rate for " + currencyCode + " is missing", message);

/// <summary>A settlement with different exchange rates has no forex account.</summary>
public sealed class MissingForexAccount(string accountTypeLabel, string? message = null) : AccountingException(
    "A Forex Differences Account of type '" + accountTypeLabel + "' is required for Settlement Entries with different exchange rates", message);

public sealed class MissingLine(string? message = null) : AccountingException(
    "An Entry must have at least one EntryLine to be posted", message);

public sealed class MissingMainAccountAmount(string? message = null) : AccountingException(
    "Compund Journal Entries must have a Main Account Amount", message);

public sealed class MissingReportingCurrency(string entityName, string? message = null) : AccountingException(
    "Entity '" + entityName + "' has no Reporting Currency defined", message);

public sealed class MissingPeriod(string entityName, int year, string? message = null) : AccountingException(
    "Entity '" + entityName + "' has no period defined for the year " + year, message);

public sealed class MissingTaxAccount(decimal taxRate, string? message = null) : AccountingException(
    taxRate + "% tax requires a Tax Account", message);

public sealed class MixedSettlement(string previous, string current, string? message = null) : AccountingException(
    "An Entry that has been " + previous + " cannot be " + current, message);

public sealed class CompoundNotAllowed(EntryKind kind, string? message = null) : AccountingException(
    kind + " Entries cannot be Compound", message);

public sealed class MultipleTaxError(string error, string? message = null) : AccountingException(
    error, message);

public sealed class NegativeAmount(string modelType, string? message = null) : AccountingException(
    modelType + " Amount cannot be negative", message);

public sealed class NegativeQuantity(string? message = null) : AccountingException(
    "EntryLine Quantity cannot be negative", message);

public sealed class OverClearance(string clearedType, decimal amount, string? message = null) : AccountingException(
    clearedType + " Entry amount remaining to be cleared is less than " + amount, message);

public sealed class PostedEntry(string action, string? message = null) : AccountingException(
    "Cannot " + action + " a posted Entry", message);

public sealed class RedundantEntry(string? message = null) : AccountingException(
    "An Entry Main Account cannot be one of the Line Accounts", message);

public sealed class SelfClearance(string? message = null) : AccountingException(
    "Entry cannot be used to clear itself", message);

public sealed class UnassignableEntry(string entryKind, string assignableCodes, string? message = null) : AccountingException(
    entryKind + " Entry cannot have settlements. Settlement Entry must be one of: " + assignableCodes, message);

public sealed class UnbalancedEntry(string? message = null) : AccountingException(
    "Total Debit amounts do not match total Credit amounts", message);

public sealed class UnclearableEntry(string entryKind, string clearableCodes, string? message = null) : AccountingException(
    entryKind + " Entry cannot be cleared. Entry to be cleared must be one of: " + clearableCodes, message);

public sealed class UnconfiguredLocale(string locale, string? message = null) : AccountingException(
    "Locale " + locale + " is not configured", message);

public sealed class UnpostedSettlement(string? message = null) : AccountingException(
    "An Unposted Entry cannot be Settled or Cleared", message);

public sealed class TaxCharge(string entryKind, string? message = null) : AccountingException(
    entryKind + " Lines cannot be Charged Tax", message);

/// <summary>Raised when an entity is required but none is set and no current user supplies one.</summary>
public sealed class MissingEntity(string? message = null) : AccountingException(
    "An entity is required: set EntityId or supply the current user's entity", message);

/// <summary>A cost centre is required by the account type of an entry's main account or a line's account.</summary>
public sealed class CostCentreRequired(string accountLabel, string? message = null) : AccountingException(
    "A Cost Centre is required for " + accountLabel, message);

/// <summary>A cost centre that is used by postings cannot be soft deleted.</summary>
public sealed class CostCentreInUse(string costCentreLabel, string? message = null) : AccountingException(
    "Cost Centre " + costCentreLabel + " cannot be deleted because postings use it", message);

/// <summary>A cost centre with a parent in the tree would be its own ancestor.</summary>
public sealed class CostCentreCycle(string costCentreLabel, string? message = null) : AccountingException(
    costCentreLabel + " cannot be its own ancestor", message);

/// <summary>A cost centre cannot be used: it is in another entity, deleted, inactive, or has an empty code.</summary>
public sealed class InvalidCostCentre(string reason, string? message = null) : AccountingException(
    "Cost Centre " + reason, message);

/// <summary>A cost centre's parent does not satisfy the parent rules.</summary>
public sealed class InvalidParentCostCentre(string reason, string? message = null) : AccountingException(
    "Parent Cost Centre " + reason, message);

/// <summary>A cost centre that has child cost centres cannot be deleted.</summary>
public sealed class HangingChildCostCentres(string? message = null) : AccountingException(
    "Cost Centre cannot be deleted because it has child Cost Centres", message);

/// <summary>A source document cannot be used: it is in another entity, deleted, or has a field that is not valid.</summary>
public sealed class InvalidSourceDocument(string reason, string? message = null) : AccountingException(
    "Source Document " + reason, message);

/// <summary>A content hash is set but is not 64 hexadecimal characters (a SHA-256 digest).</summary>
public sealed class InvalidContentHash(string? message = null) : AccountingException(
    "Content Hash must be 64 hexadecimal characters (SHA-256)", message);

/// <summary>A source document is already linked to the entry.</summary>
public sealed class DuplicateDocumentLink(string documentLabel, string? message = null) : AccountingException(
    "Source Document " + documentLabel + " is already linked to this Entry", message);

/// <summary>A source document that is linked to entries cannot be soft deleted.</summary>
public sealed class DocumentInUse(string documentLabel, string? message = null) : AccountingException(
    "Source Document " + documentLabel + " cannot be deleted because entries use it", message);

/// <summary>A source document's kind is not one of the defined kinds.</summary>
public sealed class MissingDocumentKind(string? message = null) : AccountingException(
    "Document kind is Required", message);

/// <summary>No definition exists for the entry kind.</summary>
public sealed class UnknownEntryKind(EntryKind kind, string? message = null) : AccountingException(
    "No definition exists for entry kind " + kind, message);
