namespace Accounting.Exceptions;

/// <summary>Base class of every error raised by the accounting library. Messages match upstream.</summary>
public abstract class AccountingException : Exception
{
    /// <summary>The message is the text, followed by the detail when there is one.</summary>
    protected AccountingException(string text, string? detail) : base(detail is null ? text : text + " " + detail) { }
}

/// <summary>A transaction other than a journal entry was saved to an adjusting reporting period. The label is the configured name of the journal entry type.</summary>
public sealed class AdjustingReportingPeriod(string journalEntryLabel, string? message = null) : AccountingException(
    "Only " + journalEntryLabel + " Transactions can be posted to a reporting period whose status is ADJUSTING", message);

public sealed class ClosedReportingPeriod(int year, string? message = null) : AccountingException(
    "Transaction cannot be saved because the Reporting Period for " + year + " is closed", message);

public sealed class DuplicateClosingRate(string currencyCode, int year, string? message = null) : AccountingException(
    "A Closing Rate already exists for " + currencyCode + " for " + year, message);

public sealed class EntityMismatch(string entityName, string? message = null) : AccountingException(
    "Entity '" + entityName + "' is not the Entity of the logged in User", message);

public sealed class HangingClearances(string? message = null) : AccountingException(
    "Transaction cannot be deleted because it has been used to to Clear other Transactions", message);

public sealed class HangingTransactions(string? message = null) : AccountingException(
    "Account cannot be deleted because it has existing Transactions/Balances in the current Reporting Period", message);

public sealed class InsufficientBalance(string transactionType, decimal amount, string clearedType, string? message = null) : AccountingException(
    transactionType + " Transaction does not have sufficient balance to clear " + amount + " of the " + clearedType, message);

public sealed class InvalidAccountClassBalance(string? message = null) : AccountingException(
    "Income Statement Accounts cannot have Opening Balances", message);

/// <summary>
/// An account is not of the type that is required. Give one account type label, or several when any of them is allowed.
/// </summary>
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
    "Transaction date must be earlier than the first day of the Balance's Reporting Period", message);

public sealed class InvalidBalanceTransaction(string transactionCodes, string? message = null) : AccountingException(
    "Opening Balance Transaction must be one of: " + transactionCodes, message);

public sealed class InvalidBalanceType(string balanceTypeLabels, string? message = null) : AccountingException(
    "Opening Balance Type must be one of: " + balanceTypeLabels, message);

public sealed class InvalidCategoryType(string accountTypeLabel, string categoryTypeLabel, string? message = null) : AccountingException(
    "Cannot assign " + accountTypeLabel + " Account to " + categoryTypeLabel + " Category", message);

public sealed class InvalidClearanceAccount(string? message = null) : AccountingException(
    "Assignment and Clearance Main Account must be the same", message);

public sealed class InvalidClearanceCurrency(string? message = null) : AccountingException(
    "Assignment and Clearance Currency must be the same", message);

public sealed class InvalidClearanceEntry(string? message = null) : AccountingException(
    "Transaction Entry increases the Main Account outstanding balance instead of reducing it", message);

public sealed class InvalidCurrency(string changeType, string accountName, string? message = null) : AccountingException(
    changeType + " Currency must be the same as the " + accountName + " Account Currency", message);

public sealed class InvalidPeriodStatus(string adjustingLabel, string? message = null) : AccountingException(
    "Reporting Period must have " + adjustingLabel + " status to translate foreign balances", message);

public sealed class InvalidTransaction(string? message = null) : AccountingException(
    "Compound Journal Entry Transactions can be neither Assigned nor Cleared", message);

public sealed class InvalidTransactionDate(string? message = null) : AccountingException(
    "Transaction date cannot be at the beginning of the first day of the Reporting Period. Use a Balance object instead", message);

public sealed class InvalidTransactionType(string? message = null) : AccountingException(
    "Transaction Type cannot be edited", message);

public sealed class LineItemAccount(string transactionType, string accountTypeLabels, string? message = null) : AccountingException(
    transactionType + " LineItem Account must be of type " + accountTypeLabels, message);

public sealed class MainAccount(string transactionType, string accountTypeLabel, string? message = null) : AccountingException(
    transactionType + " Main Account must be of type " + accountTypeLabel, message);

public sealed class MissingAccount(string statementType, string? message = null) : AccountingException(
    statementType + " Transactions require an Account", message);

public sealed class MissingAccountType(string? message = null) : AccountingException(
    "Account type is Required", message);

public sealed class MissingClosingRate(string currencyCode, string? message = null) : AccountingException(
    "Closing Rate for " + currencyCode + " is missing", message);

/// <summary>An assignment with different exchange rates has no forex account. The label is the configured name of the non operating revenue account type.</summary>
public sealed class MissingForexAccount(string accountTypeLabel, string? message = null) : AccountingException(
    "A Forex Differences Account of type '" + accountTypeLabel + "' is required for Assignment Transactions with different exchange rates", message);

public sealed class MissingLineItem(string? message = null) : AccountingException(
    "A Transaction must have at least one LineItem to be posted", message);

public sealed class MissingMainAccountAmount(string? message = null) : AccountingException(
    "Compund Journal Entries must have a Main Account Amount", message);

public sealed class MissingReportingCurrency(string entityName, string? message = null) : AccountingException(
    "Entity '" + entityName + "' has no Reporting Currency defined", message);

public sealed class MissingReportingPeriod(string entityName, int year, string? message = null) : AccountingException(
    "Entity '" + entityName + "' has no reporting period defined for the year " + year, message);

public sealed class MissingVatAccount(decimal vatRate, string? message = null) : AccountingException(
    vatRate + "% VAT requires a Vat Account", message);

public sealed class MixedAssignment(string previous, string current, string? message = null) : AccountingException(
    "A Transaction that has been " + previous + " cannot be " + current, message);

public sealed class MultipleVatError(string error, string? message = null) : AccountingException(
    error, message);

public sealed class NegativeAmount(string modelType, string? message = null) : AccountingException(
    modelType + " Amount cannot be negative", message);

public sealed class NegativeQuantity(string? message = null) : AccountingException(
    "LineItem Quantity cannot be negative", message);

public sealed class OverClearance(string clearedType, decimal amount, string? message = null) : AccountingException(
    clearedType + " Transaction amount remaining to be cleared is less than " + amount, message);

public sealed class PostedTransaction(string action, string? message = null) : AccountingException(
    "Cannot " + action + " a posted Transaction", message);

public sealed class RedundantTransaction(string? message = null) : AccountingException(
    "A Transaction Main Account cannot be one of the Line Item Accounts", message);

public sealed class SelfClearance(string? message = null) : AccountingException(
    "Transaction cannot be used to clear itself", message);

public sealed class UnassignableTransaction(string transactionType, string assignableCodes, string? message = null) : AccountingException(
    transactionType + " Transaction cannot have assignments. Assignment Transaction must be one of: " + assignableCodes, message);

public sealed class UnbalancedTransaction(string? message = null) : AccountingException(
    "Total Debit amounts do not match total Credit amounts", message);

public sealed class UnclearableTransaction(string transactionType, string clearableCodes, string? message = null) : AccountingException(
    transactionType + " Transaction cannot be cleared. Transaction to be cleared must be one of: " + clearableCodes, message);

public sealed class UnconfiguredLocale(string locale, string? message = null) : AccountingException(
    "Locale " + locale + " is not configured", message);

public sealed class UnpostedAssignment(string? message = null) : AccountingException(
    "An Unposted Transaction cannot be Assigned or Cleared", message);

public sealed class VatCharge(string transactionType, string? message = null) : AccountingException(
    transactionType + " LineItems cannot be Charged VAT", message);

/// <summary>Raised when an entity is required but none is set and no current user supplies one.</summary>
public sealed class MissingEntity(string? message = null) : AccountingException(
    "An entity is required: set EntityId or supply the current user's entity", message);
