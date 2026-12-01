using Microsoft.AspNetCore.DataProtection;

namespace Naqel.Data;

/// <summary>
/// Encrypts secrets with ASP.NET Core data protection, with its keys in a folder of their own. On Windows, the keys
/// themselves are encrypted for the user with DPAPI; elsewhere, the folder's permissions protect them.
/// </summary>
public sealed class DataProtectionSecretProtector : ISecretProtector
{
    private readonly IDataProtector _protector;

    /// <summary>
    /// A protector with its keys in <paramref name="keysDirectory"/>, which it creates when needed.
    /// </summary>
    public DataProtectionSecretProtector(string keysDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(keysDirectory);
        var provider = DataProtectionProvider.Create(new DirectoryInfo(keysDirectory), builder =>
        {
            builder.SetApplicationName("Naqel");
            if (OperatingSystem.IsWindows())
            {
                builder.ProtectKeysWithDpapi();
            }
        });
        _protector = provider.CreateProtector("Naqel.Secrets");
    }

    /// <inheritdoc />
    public string Protect(string value) => _protector.Protect(value);

    /// <inheritdoc />
    public string Unprotect(string value) => _protector.Unprotect(value);
}
