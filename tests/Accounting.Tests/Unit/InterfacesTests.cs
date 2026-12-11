using Accounting.Interfaces;
using Accounting.Models;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

public class InterfacesTests
{
    [Fact]
    public void TypesImplementTheirMarkerInterfaces()
    {
        Assert.True(typeof(CashSale).IsAssignableTo(typeof(ISells)));
        Assert.True(typeof(ClientInvoice).IsAssignableTo(typeof(ISells)));
        Assert.True(typeof(CreditNote).IsAssignableTo(typeof(ISells)));
        Assert.True(typeof(CashPurchase).IsAssignableTo(typeof(IBuys)));
        Assert.True(typeof(SupplierBill).IsAssignableTo(typeof(IBuys)));
        Assert.True(typeof(DebitNote).IsAssignableTo(typeof(IBuys)));
        Assert.True(typeof(Transaction).IsAssignableTo(typeof(IAssignable)));
        Assert.True(typeof(Transaction).IsAssignableTo(typeof(IClearable)));
        Assert.True(typeof(Balance).IsAssignableTo(typeof(IClearable)));
        Assert.True(typeof(Account).IsAssignableTo(typeof(IRecyclable)));
        Assert.True(typeof(Entity).IsAssignableTo(typeof(IRecyclable)));
        Assert.True(typeof(Account).IsAssignableTo(typeof(ISegregatable)));
        Assert.True(typeof(Ledger).IsAssignableTo(typeof(ISegregatable)));
    }

    [Fact]
    public void TypesWithoutMarkersDoNotImplementThem()
    {
        Assert.False(typeof(Assignment).IsAssignableTo(typeof(IAssignable)));
        Assert.False(typeof(Assignment).IsAssignableTo(typeof(IClearable)));
        Assert.False(typeof(ClientReceipt).IsAssignableTo(typeof(ISells)));
        Assert.False(typeof(JournalEntry).IsAssignableTo(typeof(IBuys)));
        Assert.False(typeof(Ledger).IsAssignableTo(typeof(IRecyclable)));
        Assert.False(typeof(Entity).IsAssignableTo(typeof(ISegregatable)));
    }
}
