using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Accounting.Extensions;

/// <summary>Registers the library with a service collection.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Registers <see cref="AccountingOptions"/> as a singleton.</summary>
    public static IServiceCollection AddAccounting(this IServiceCollection services, Action<AccountingOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new AccountingOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        return services;
    }

    /// <summary>Registers <see cref="AccountingOptions"/> as a singleton.</summary>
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
