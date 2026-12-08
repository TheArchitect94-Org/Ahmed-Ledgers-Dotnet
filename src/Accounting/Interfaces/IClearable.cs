namespace Accounting.Interfaces;

/// <summary>
/// Marks a record that can be cleared by an assignment: a client invoice, supplier bill, journal entry or balance. Upstream's
/// Clearable.
/// </summary>
public interface IClearable;
