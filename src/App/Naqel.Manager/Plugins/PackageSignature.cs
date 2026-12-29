using System.Security.Cryptography;
using NuGet.Common;
using NuGet.Packaging;
using NuGet.Packaging.Signing;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace Naqel.Manager;

/// <summary>
/// Checks a package as its source signed it: one that says it signs each package it has, as nuget.org does, hands over none
/// that isn't, or that was changed since, wherever that happened on the way. Which certificates it signs with it says
/// itself. A source that doesn't sign, such as a folder, isn't asked for it.
/// </summary>
internal static class PackageSignature
{
    /// <summary>
    /// The certificates a source signs its packages with, by their SHA-256 fingerprints, or <c>null</c> for one that doesn't
    /// say it signs them all.
    /// </summary>
    public static async Task<IReadOnlySet<string>?> CertificatesOfAsync(string source, CancellationToken cancellationToken)
    {
        var signing = await Repository.Factory.GetCoreV3(source).GetResourceAsync<RepositorySignatureResource>(cancellationToken).ConfigureAwait(false);
        return signing is { AllRepositorySigned: true }
            ? signing.RepositoryCertificateInfos
                .Select(certificate => certificate.Fingerprints[NuGet.Common.HashAlgorithmName.SHA256.ConvertToOidString()])
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>
    /// Checks <paramref name="package"/>, the one <paramref name="source"/> has as <paramref name="id"/> in
    /// <paramref name="version"/>, and that one of <paramref name="certificates"/> signed it, unless there are none to ask for.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't that package, or isn't as its source signed it</exception>
    public static async Task CheckAsync(Stream package, string source, string id, NuGetVersion version, IReadOnlySet<string>? certificates, CancellationToken cancellationToken)
    {
        package.Position = 0;
        using var reader = new PackageArchiveReader(package, leaveStreamOpen: true);
        // Signed too, but another plugin, or an older version of this one
        var identity = reader.NuspecReader.GetIdentity();
        if (!identity.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || identity.Version != version)
        {
            throw new InvalidDataException($"{source} answered with {identity} for {id} {version}");
        }
        if (certificates == null)
        {
            return;
        }
        try
        {
            var primary = await reader.GetPrimarySignatureAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new SignatureException("it isn't signed");
            // The source's signature is the package's own, or over its author's
            Signature? sources = primary as RepositoryPrimarySignature ?? (Signature?)RepositoryCountersignature.GetRepositoryCountersignature(primary);
            if (sources?.SignerInfo.Certificate is not { } certificate || !certificates.Contains(Convert.ToHexString(SHA256.HashData(certificate.RawData))))
            {
                throw new SignatureException("another signed it");
            }
            // The certificate is the very one the source names, so who issued it and whether it has run out since say no more
            primary.SignerInfo.CheckSignature(verifySignatureOnly: true);
            sources.SignerInfo.CheckSignature(verifySignatureOnly: true);
            await reader.ValidateIntegrityAsync(primary.SignatureContent, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SignatureException or CryptographicException)
        {
            throw new InvalidDataException($"The package {id} isn't as {source} signed it: {ex.Message}", ex);
        }
    }
}
