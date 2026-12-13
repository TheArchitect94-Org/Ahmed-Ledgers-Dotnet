using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;

namespace Ahmed.Ledgers.Services;

/// <summary>A party's statement over a period, with its opening and closing balances and the aging of its open receivables at the end date.</summary>
public sealed record StatementOfAccountResult(Party Party, decimal OpeningBalance, decimal ClosingBalance,
    IReadOnlyList<PartyStatementRow> Rows, IReadOnlyList<PartyAgingBucket> Aging);

/// <summary>The statement of account of a party: its postings and balances, and the aging of what it owes.</summary>
public static class StatementOfAccount
{
    /// <summary>The party's statement from start to the end of end, with the receivables of the party aged at end. An account limits the statement to that account, as in the party statement.</summary>
    public static async Task<StatementOfAccountResult> GetAsync(LedgerDbContext db, Party party, DateTime start, DateTime end,
        CancellationToken ct = default, Account? account = null)
    {
        var entity = await db.RequireEntityAsync(party.EntityId, ct);
        db.RequireUserEntity(entity);

        var statement = await PartyReport.StatementAsync(db, party, start, end, ct, account);
        var receivables = (await OpenItems.GetAsync(db, entity, end, AccountType.Receivable, ct)).Rows
            .Where(r => r.Party?.Id == party.Id);
        var aging = PartyAging.Buckets(receivables, db.LedgerOptions.AgingScheduleBrackets, end);

        return new StatementOfAccountResult(statement.Party, statement.OpeningBalance, statement.ClosingBalance, statement.Rows, aging);
    }
}
