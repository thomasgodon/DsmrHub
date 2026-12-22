using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using DsmrHub.Infrastructure.Options;

namespace DsmrHub.Infrastructure.Mqtt;

/// <summary>Whether a broker certificate was accepted, and when not, why.</summary>
internal sealed record CertificateVerdict(bool Accepted, string? Reason)
{
    public static readonly CertificateVerdict Ok = new(true, null);

    public static CertificateVerdict Refused(string reason) => new(false, reason);
}

/// <summary>
/// Decides whether the broker's certificate is accepted. Three modes:
/// the system's trusted CAs (default), a private CA from <c>CaCertificatePath</c>, or anything at all
/// (<c>AllowUntrustedCertificates</c>, the last resort). In the first two the name is always checked
/// against the configured host.
/// </summary>
internal sealed class BrokerCertificateValidator
{
    public const string UntrustedChain = "untrusted chain";
    public const string NameMismatch = "name mismatch";
    public const string Expired = "expired or not yet valid";
    public const string NoCertificate = "the broker presented no certificate";

    private readonly X509Certificate2Collection? _authorities;
    private readonly bool _acceptAny;

    private BrokerCertificateValidator(X509Certificate2Collection? authorities, bool acceptAny)
    {
        _authorities = authorities;
        _acceptAny = acceptAny;
    }

    /// <summary>Trusts what the operating system trusts.</summary>
    public static BrokerCertificateValidator SystemTrust() => new(null, false);

    /// <summary>Trusts only chains that end in one of <paramref name="authorities"/>.</summary>
    public static BrokerCertificateValidator ForAuthorities(X509Certificate2Collection authorities) => new(authorities, false);

    /// <summary>Accepts every certificate: the connection is encrypted, the broker's identity is not proven.</summary>
    public static BrokerCertificateValidator AcceptAny() => new(null, true);

    /// <summary>
    /// Builds the validator the options ask for. Returns false with an <paramref name="error"/> when the
    /// CA file is missing or unreadable: the hub then stays off MQTT rather than connect unchecked.
    /// </summary>
    public static bool TryCreate(MqttOptions options, out BrokerCertificateValidator validator, out string? error)
    {
        error = null;

        if (options.AllowUntrustedCertificates)
        {
            validator = AcceptAny();
            return true;
        }

        if (string.IsNullOrWhiteSpace(options.CaCertificatePath))
        {
            validator = SystemTrust();
            return true;
        }

        validator = SystemTrust();
        var path = options.CaCertificatePath;
        try
        {
            if (File.Exists(path) is false)
            {
                error = $"CaCertificatePath '{path}' does not exist";
                return false;
            }

            var authorities = new X509Certificate2Collection();
            authorities.ImportFromPemFile(path);
            if (authorities.Count == 0)
            {
                error = $"CaCertificatePath '{path}' contains no PEM certificate";
                return false;
            }

            validator = ForAuthorities(authorities);
            return true;
        }
        catch (Exception ex)
        {
            error = $"CaCertificatePath '{path}' could not be read: {ex.Message}";
            return false;
        }
    }

    /// <param name="certificate">The certificate the broker presented.</param>
    /// <param name="chain">The chain the TLS stack built against the system's CAs; also carries the intermediates the broker sent.</param>
    /// <param name="errors">What the TLS stack found wrong, judged against the system's CAs.</param>
    /// <param name="host">The configured broker host, which the certificate must be issued for.</param>
    public CertificateVerdict Validate(X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors, string host)
    {
        if (_acceptAny) return CertificateVerdict.Ok;

        if (certificate is null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
        {
            return CertificateVerdict.Refused(NoCertificate);
        }

        if (_authorities is null)
        {
            if (errors == SslPolicyErrors.None) return CertificateVerdict.Ok;

            return CertificateVerdict.Refused(
                errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) ? NameMismatch : Describe(chain));
        }

        // Private CA: the system's verdict on the chain does not count, so build the chain again against
        // the configured authorities only. The name check stays.
        var leaf = certificate as X509Certificate2 ?? new X509Certificate2(certificate);

        using var privateChain = new X509Chain();
        privateChain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        privateChain.ChainPolicy.CustomTrustStore.AddRange(_authorities);
        privateChain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (chain is not null)
        {
            privateChain.ChainPolicy.ExtraStore.AddRange(chain.ChainPolicy.ExtraStore);
            foreach (var element in chain.ChainElements)
            {
                privateChain.ChainPolicy.ExtraStore.Add(element.Certificate);
            }
        }

        if (privateChain.Build(leaf) is false) return CertificateVerdict.Refused(Describe(privateChain));

        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch) || leaf.MatchesHostname(host) is false)
        {
            return CertificateVerdict.Refused(NameMismatch);
        }

        return CertificateVerdict.Ok;
    }

    private static string Describe(X509Chain? chain)
    {
        if (chain is null) return UntrustedChain;

        var flags = X509ChainStatusFlags.NoError;
        foreach (var status in chain.ChainStatus) flags |= status.Status;

        if (flags.HasFlag(X509ChainStatusFlags.NotTimeValid)) return Expired;
        if (flags.HasFlag(X509ChainStatusFlags.UntrustedRoot) || flags.HasFlag(X509ChainStatusFlags.PartialChain)) return UntrustedChain;

        return flags == X509ChainStatusFlags.NoError ? UntrustedChain : $"{UntrustedChain} ({flags})";
    }
}
