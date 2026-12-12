using Accounting;
using Accounting.Entries;
using Accounting.Models;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

public class EntryKindCharacterizationTests
{
    private sealed record KindCase(
        EntryKind Kind,
        Type ClrType,
        AccountType MainType,
        bool? FixedCredited,
        Func<long, Entry> Create);

    private static readonly KindCase[] Cases =
    [
        new(EntryKind.CashSale, typeof(CashSale), AccountType.Bank, false,
            id => new CashSale { AccountId = id, EntryDate = DateTime.Now, Narration = "sale" }),
        new(EntryKind.Invoice, typeof(SalesInvoice), AccountType.Receivable, false,
            id => new SalesInvoice { AccountId = id, EntryDate = DateTime.Now, Narration = "invoice" }),
        new(EntryKind.CreditNote, typeof(CreditNote), AccountType.Receivable, true,
            id => new CreditNote { AccountId = id, EntryDate = DateTime.Now, Narration = "note" }),
        new(EntryKind.Receipt, typeof(SalesReceipt), AccountType.Receivable, true,
            id => new SalesReceipt { AccountId = id, EntryDate = DateTime.Now, Narration = "receipt" }),
        new(EntryKind.CashPurchase, typeof(CashPurchase), AccountType.Bank, true,
            id => new CashPurchase { AccountId = id, EntryDate = DateTime.Now, Narration = "purchase" }),
        new(EntryKind.Bill, typeof(PurchaseBill), AccountType.Payable, true,
            id => new PurchaseBill { AccountId = id, EntryDate = DateTime.Now, Narration = "bill" }),
        new(EntryKind.DebitNote, typeof(DebitNote), AccountType.Payable, false,
            id => new DebitNote { AccountId = id, EntryDate = DateTime.Now, Narration = "note" }),
        new(EntryKind.Payment, typeof(PurchasePayment), AccountType.Payable, false,
            id => new PurchasePayment { AccountId = id, EntryDate = DateTime.Now, Narration = "payment" }),
        new(EntryKind.Contra, typeof(BankTransfer), AccountType.Bank, false,
            id => new BankTransfer { AccountId = id, EntryDate = DateTime.Now, Narration = "contra" }),
        new(EntryKind.Journal, typeof(JournalEntry), AccountType.Bank, null,
            id => new JournalEntry { AccountId = id, EntryDate = DateTime.Now, Narration = "journal" }),
    ];

    public static IEnumerable<object[]> KindData => Cases.Select(c => new object[] { c.Kind });

    private static KindCase CaseOf(EntryKind kind) => Cases.Single(c => c.Kind == kind);

    [Fact]
    public async Task ModelHasNoPendingChanges()
    {
        await using var h = await Harness.CreateAsync();

        Assert.False(h.Db.Database.HasPendingModelChanges());
    }

    [Theory]
    [MemberData(nameof(KindData))]
    public async Task SavedKindReloadsWithItsTypeStoredCodeAndNumbering(EntryKind kind)
    {
        var kindCase = CaseOf(kind);
        var code = EntryKinds.Code(kind);
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(kindCase.MainType);
        var prefix = $"{code}{h.Period.PeriodCount:00}/";

        var first = kindCase.Create(account.Id);
        h.Db.Entries.Add(first);
        await h.Db.SaveChangesAsync();
        Assert.Equal(prefix + "0001", first.Number);

        await using var reloaded = h.ContextFor(h.Entity.Id);
        var found = await reloaded.Entries.FirstAsync(e => e.Id == first.Id);
        Assert.Equal(kindCase.ClrType, found.GetType());
        Assert.Equal(kind, found.EntryKind);
        Assert.Equal(first.Number, found.Number);

        var table = reloaded.Model.FindEntityType(typeof(Entry))!.GetTableName()!;
        await using var command = reloaded.Database.GetDbConnection().CreateCommand();
        command.CommandText = $"SELECT entry_kind FROM \"{table}\" WHERE id = @id";
        var id = command.CreateParameter();
        id.ParameterName = "@id";
        id.Value = first.Id;
        command.Parameters.Add(id);
        Assert.Equal(code, (string?)await command.ExecuteScalarAsync());

        var second = kindCase.Create(account.Id);
        h.Db.Entries.Add(second);
        await h.Db.SaveChangesAsync();
        Assert.Equal(prefix + "0002", second.Number);

        if (kindCase.FixedCredited is { } fixedSide)
        {
            found.Credited = !fixedSide;
            Assert.Equal(fixedSide, found.Credited);
        }
        else
        {
            found.Credited = false;
            Assert.False(found.Credited);
        }
    }

    [Fact]
    public void EveryEntryKindHasACase()
    {
        var defined = Enum.GetValues<EntryKind>().OrderBy(k => (int)k).ToList();
        var tested = Cases.Select(c => c.Kind).OrderBy(k => (int)k).ToList();

        Assert.Equal(defined, tested);
    }

    [Theory]
    [InlineData(EntryKind.CashSale, "CS")]
    [InlineData(EntryKind.Invoice, "IN")]
    [InlineData(EntryKind.CreditNote, "CN")]
    [InlineData(EntryKind.Receipt, "RC")]
    [InlineData(EntryKind.CashPurchase, "CP")]
    [InlineData(EntryKind.Bill, "BL")]
    [InlineData(EntryKind.DebitNote, "DN")]
    [InlineData(EntryKind.Payment, "PY")]
    [InlineData(EntryKind.Contra, "CE")]
    [InlineData(EntryKind.Journal, "JN")]
    public void CodeIsTheTwoLetterStoredCode(EntryKind kind, string code) =>
        Assert.Equal(code, EntryKinds.Code(kind));
}
