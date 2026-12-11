using System.Security.Cryptography;
using Accounting.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Tests.Unit;

/// <summary>The service registration of the library: <see cref="ServiceCollectionExtensions.AddAccounting(IServiceCollection, Action{AccountingOptions}?)"/> and its configuration overload.</summary>
public class ServiceCollectionTests
{
    [Fact]
    public void AddAccountingRegistersOptionsConfiguredByTheAction()
    {
        var services = new ServiceCollection().AddAccounting(options =>
        {
            options.TablePrefix = "ledger_";
            options.HashSeed = "seed";
        });

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<AccountingOptions>();

        Assert.Equal("ledger_", options.TablePrefix);
        Assert.Equal("seed", options.HashSeed);
        Assert.Same(options, provider.GetRequiredService<AccountingOptions>());
    }

    [Fact]
    public void AddAccountingWithoutAnActionUsesTheDefaults()
    {
        using var provider = new ServiceCollection().AddAccounting().BuildServiceProvider();
        var options = provider.GetRequiredService<AccountingOptions>();

        Assert.Equal("accounting_", options.TablePrefix);
        Assert.Equal(4, options.ForexScale);
        Assert.Equal(HashAlgorithmName.SHA256, options.HashingAlgorithm);
        Assert.Null(options.HashSeed);
    }

    [Fact]
    public void AddAccountingBindsOptionsFromAConfigurationSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Accounting:TablePrefix"] = "ledger_",
                ["Accounting:ForexScale"] = "2",
                ["Accounting:HashSeed"] = "from-config",
                ["Accounting:HashingAlgorithm"] = "SHA512",
            })
            .Build();

        using var provider = new ServiceCollection()
            .AddAccounting(configuration.GetSection("Accounting"))
            .BuildServiceProvider();
        var options = provider.GetRequiredService<AccountingOptions>();

        Assert.Equal("ledger_", options.TablePrefix);
        Assert.Equal(2, options.ForexScale);
        Assert.Equal("from-config", options.HashSeed);
        Assert.Equal(HashAlgorithmName.SHA512, options.HashingAlgorithm);
    }

    [Fact]
    public void AddAccountingRejectsAnUnknownHashingAlgorithm()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Accounting:HashingAlgorithm"] = "CRC32" })
            .Build();

        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddAccounting(configuration.GetSection("Accounting")));
    }

    [Theory]
    [InlineData("md5", "MD5")]
    [InlineData("sha1", "SHA1")]
    [InlineData("SHA-384", "SHA384")]
    [InlineData("sha3_256", "SHA3-256")]
    public void HashingAlgorithmNamesAreReadLeniently(string configured, string expected)
    {
        Assert.Equal(expected, ServiceCollectionExtensions.ParseHashAlgorithm(configured).Name);
    }
}
