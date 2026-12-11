using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Extensions;

/// <summary>
/// Registers the library with a service collection. This is the .NET counterpart of upstream's service provider, which
/// registered the configuration, the commands and the migrations. Here the registration is only <see cref="AccountingOptions"/>:
/// the host registers its own <see cref="Data.AccountingDbContext"/> (and <see cref="Data.IAccountingUserContext"/>), with the
/// options resolved from the container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="AccountingOptions"/> as a singleton. The action configures it; without one, the defaults are used.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Sets the options, for example the table prefix or the hash seed.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddAccounting(this IServiceCollection services, Action<AccountingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new AccountingOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        return services;
    }

    /// <summary>
    /// Registers <see cref="AccountingOptions"/> as a singleton, bound from a configuration section such as
    /// <c>Accounting</c> in <c>appsettings.json</c>. Scalar settings bind by name. <c>HashingAlgorithm</c> is read as the name
    /// of a hash algorithm (MD5, SHA1, SHA256, SHA384, SHA512 or SHA3_256, SHA3_384, SHA3_512 where the platform supports them). List and dictionary settings add to the defaults rather than replace
    /// them, as the configuration binder does.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="section">The configuration section holding the options.</param>
    /// <returns>The same service collection, for chaining.</returns>
    public static IServiceCollection AddAccounting(this IServiceCollection services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        return services.AddAccounting(options =>
        {
            section.Bind(options);

            if (section[nameof(AccountingOptions.HashingAlgorithm)] is { Length: > 0 } algorithm)
            {
                options.HashingAlgorithm = ParseHashAlgorithm(algorithm);
            }
        });
    }

    /// <summary>Reads an algorithm name such as <c>sha256</c>, <c>SHA-512</c> or <c>sha3_256</c>.</summary>
    internal static HashAlgorithmName ParseHashAlgorithm(string name)
    {
        var key = name.Replace("-", string.Empty).Replace("_", string.Empty).ToUpperInvariant();
        var algorithm = key switch
        {
            "MD5" => HashAlgorithmName.MD5,
            "SHA1" => HashAlgorithmName.SHA1,
            "SHA256" => HashAlgorithmName.SHA256,
            "SHA384" => HashAlgorithmName.SHA384,
            "SHA512" => HashAlgorithmName.SHA512,
            "SHA3256" => HashAlgorithmName.SHA3_256,
            "SHA3384" => HashAlgorithmName.SHA3_384,
            "SHA3512" => HashAlgorithmName.SHA3_512,
            _ => throw new InvalidOperationException(
                $"{nameof(AccountingOptions.HashingAlgorithm)} must be one of MD5, SHA1, SHA256, SHA384, SHA512, SHA3_256, SHA3_384 or SHA3_512, not {name}."),
        };

        return algorithm;
    }
}
