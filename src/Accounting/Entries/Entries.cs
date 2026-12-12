using Accounting.Exceptions;
using Accounting.Models;

namespace Accounting.Entries;

internal static class Rules
{
    internal static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    internal static string TypeLabel(AccountingOptions options, EntryKind type) =>
        options.EntryNames.TryGetValue(type, out var label) ? label : EntryKinds.Code(type);

    internal static void RequireMain(AccountingOptions options, EntryKind type, Account? account, AccountType required)
    {
        if (account is null || account.AccountType != required)
        {
            throw new MainAccount(TypeLabel(options, type), Label(options, required));
        }
    }

    internal static void RequireLine(AccountingOptions options, EntryKind type, Account account, params AccountType[] allowed)
    {
        if (!allowed.Contains(account.AccountType))
        {
            throw new LineAccount(TypeLabel(options, type), string.Join(", ", allowed.Select(a => Label(options, a))));
        }
    }

    internal static void RequireNoTax(AccountingOptions options, EntryKind type, EntryLine entryLine)
    {
        if (entryLine.EffectiveTaxTotal > 0)
        {
            throw new TaxCharge(TypeLabel(options, type));
        }
    }

    internal static bool CreditedOf(EntryKind type) => EntryKindRegistry.For(type).MainSide == Side.Credit;

    internal static void CheckMain(AccountingOptions options, EntryKind type, Account? account)
    {
        var types = EntryKindRegistry.For(type).MainAccountTypes;
        if (types.Length > 0)
        {
            RequireMain(options, type, account, types.Single());
        }
    }

    internal static void CheckLine(AccountingOptions options, EntryKind type, Account account)
    {
        var types = EntryKindRegistry.For(type).LineAccountTypes;
        if (types.Length > 0)
        {
            RequireLine(options, type, account, types);
        }
    }

    internal static void CheckTax(AccountingOptions options, EntryKind type, EntryLine entryLine)
    {
        if (!EntryKindRegistry.For(type).AllowsTax)
        {
            RequireNoTax(options, type, entryLine);
        }
    }
}
