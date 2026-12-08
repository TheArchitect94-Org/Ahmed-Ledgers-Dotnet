using Accounting;
using Accounting.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Accounting.Tests;

/// <summary>
/// Creates the context for the EF Core tools (<c>dotnet ef migrations add</c>). It uses the default options and SQLite, so
/// the generated migrations are for the default table prefix and the SQLite provider.
/// </summary>
public sealed class AccountingDesignTimeFactory : IDesignTimeDbContextFactory<AccountingDbContext>
{
    public AccountingDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder().UseSqlite("Data Source=design-time.db").Options, new AccountingOptions());
}
