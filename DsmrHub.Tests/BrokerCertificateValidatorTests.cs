using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

/// <summary>
/// The certificates are generated inside the test: two CAs and leaves signed by them. No files, except
/// where reading the CA file is the thing under test.
/// </summary>
public sealed class BrokerCertificateValidatorTests : IDisposable
{
    private const string Host = "mqtt.example.lan";

    // What the TLS stack reports for a broker with a private CA: the system does not know the chain.
    private const SslPolicyErrors SystemDoesNotTrustIt = SslPolicyErrors.RemoteCertificateChainErrors;

    private readonly List<IDisposable> _disposables = new();
    private readonly X509Certificate2 _authority;
    private readonly X509Certificate2 _otherAuthority;

    public BrokerCertificateValidatorTests()
    {
        _authority = CreateAuthority("Test CA");
        _otherAuthority = CreateAuthority("Some other CA");
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables) disposable.Dispose();
    }

    private X509Certificate2 CreateAuthority(string name)
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _disposables.Add(key);

        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddYears(1));
        _disposables.Add(certificate);
        return certificate;
    }

    private X509Certificate2 CreateLeaf(X509Certificate2 authority, string host, bool expired = false)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

        var notBefore = DateTimeOffset.UtcNow.AddDays(-10);
        var notAfter = expired ? DateTimeOffset.UtcNow.AddDays(-1) : DateTimeOffset.UtcNow.AddDays(30);

        var certificate = request.Create(authority, notBefore, notAfter, RandomNumberGenerator.GetBytes(8));
        _disposables.Add(certificate);
        return certificate;
    }

    private BrokerCertificateValidator TrustingTheTestAuthority() =>
        BrokerCertificateValidator.ForAuthorities([_authority]);

    [Fact]
    public void PrivateCa_AcceptsALeafOfTheConfiguredAuthority()
    {
        var verdict = TrustingTheTestAuthority().Validate(CreateLeaf(_authority, Host), null, SystemDoesNotTrustIt, Host);

        Assert.True(verdict.Accepted, verdict.Reason);
    }

    [Fact]
    public void PrivateCa_RefusesALeafOfAnotherAuthority()
    {
        var verdict = TrustingTheTestAuthority().Validate(CreateLeaf(_otherAuthority, Host), null, SystemDoesNotTrustIt, Host);

        Assert.False(verdict.Accepted);
        Assert.Equal(BrokerCertificateValidator.UntrustedChain, verdict.Reason);
    }

    [Fact]
    public void PrivateCa_RefusesANameMismatch_AlsoWithTheRightAuthority()
    {
        var verdict = TrustingTheTestAuthority().Validate(CreateLeaf(_authority, "another-host.example.lan"), null, SystemDoesNotTrustIt, Host);

        Assert.False(verdict.Accepted);
        Assert.Equal(BrokerCertificateValidator.NameMismatch, verdict.Reason);
    }

    [Fact]
    public void PrivateCa_RefusesANameMismatchReportedByTheTlsStack()
    {
        var errors = SystemDoesNotTrustIt | SslPolicyErrors.RemoteCertificateNameMismatch;

        var verdict = TrustingTheTestAuthority().Validate(CreateLeaf(_authority, Host), null, errors, Host);

        Assert.False(verdict.Accepted);
        Assert.Equal(BrokerCertificateValidator.NameMismatch, verdict.Reason);
    }

    [Fact]
    public void PrivateCa_RefusesAnExpiredLeaf()
    {
        var verdict = TrustingTheTestAuthority().Validate(CreateLeaf(_authority, Host, expired: true), null, SystemDoesNotTrustIt, Host);

        Assert.False(verdict.Accepted);
        Assert.Equal(BrokerCertificateValidator.Expired, verdict.Reason);
    }

    [Fact]
    public void PrivateCa_AcceptsASelfSignedBrokerCertificate_WhenItIsTheConfiguredAuthority()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={Host}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(Host);
        request.CertificateExtensions.Add(names.Build());
        using var selfSigned = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        var verdict = BrokerCertificateValidator.ForAuthorities([selfSigned]).Validate(selfSigned, null, SystemDoesNotTrustIt, Host);

        Assert.True(verdict.Accepted, verdict.Reason);
    }

    [Fact]
    public void AllowUntrustedCertificates_AcceptsAllOfThem()
    {
        var validator = BrokerCertificateValidator.AcceptAny();

        Assert.True(validator.Validate(CreateLeaf(_authority, Host), null, SystemDoesNotTrustIt, Host).Accepted);
        Assert.True(validator.Validate(CreateLeaf(_otherAuthority, Host), null, SystemDoesNotTrustIt, Host).Accepted);
        Assert.True(validator.Validate(
            CreateLeaf(_authority, "another-host.example.lan"),
            null,
            SystemDoesNotTrustIt | SslPolicyErrors.RemoteCertificateNameMismatch,
            Host).Accepted);
    }

    [Fact]
    public void SystemTrust_FollowsTheTlsStack()
    {
        var validator = BrokerCertificateValidator.SystemTrust();
        var leaf = CreateLeaf(_authority, Host);

        Assert.True(validator.Validate(leaf, null, SslPolicyErrors.None, Host).Accepted);

        var untrusted = validator.Validate(leaf, null, SslPolicyErrors.RemoteCertificateChainErrors, Host);
        Assert.False(untrusted.Accepted);
        Assert.Equal(BrokerCertificateValidator.UntrustedChain, untrusted.Reason);

        var mismatch = validator.Validate(leaf, null, SslPolicyErrors.RemoteCertificateNameMismatch, Host);
        Assert.False(mismatch.Accepted);
        Assert.Equal(BrokerCertificateValidator.NameMismatch, mismatch.Reason);
    }

    [Fact]
    public void NoCertificate_IsRefused()
    {
        var verdict = TrustingTheTestAuthority().Validate(null, null, SslPolicyErrors.RemoteCertificateNotAvailable, Host);

        Assert.False(verdict.Accepted);
        Assert.Equal(BrokerCertificateValidator.NoCertificate, verdict.Reason);
    }

    [Fact]
    public void TryCreate_WithoutCaPath_UsesSystemTrust()
    {
        Assert.True(BrokerCertificateValidator.TryCreate(new MqttOptions { UseTls = true }, out var validator, out var error));
        Assert.Null(error);
        Assert.False(validator.Validate(CreateLeaf(_authority, Host), null, SystemDoesNotTrustIt, Host).Accepted);
    }

    [Fact]
    public void TryCreate_ReadsTheCaFromAPemFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dsmrhub-test-ca-{Guid.NewGuid():N}.crt");
        File.WriteAllText(path, _authority.ExportCertificatePem());
        try
        {
            Assert.True(BrokerCertificateValidator.TryCreate(new MqttOptions { UseTls = true, CaCertificatePath = path }, out var validator, out var error));
            Assert.Null(error);
            Assert.True(validator.Validate(CreateLeaf(_authority, Host), null, SystemDoesNotTrustIt, Host).Accepted);
            Assert.False(validator.Validate(CreateLeaf(_otherAuthority, Host), null, SystemDoesNotTrustIt, Host).Accepted);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TryCreate_ReportsAMissingCaFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"no-such-ca-{Guid.NewGuid():N}.crt");

        Assert.False(BrokerCertificateValidator.TryCreate(new MqttOptions { UseTls = true, CaCertificatePath = path }, out _, out var error));
        Assert.Contains(path, error);
    }

    [Fact]
    public void TryCreate_ReportsAnUnreadableCaFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dsmrhub-test-not-a-ca-{Guid.NewGuid():N}.crt");
        File.WriteAllText(path, "this is not a certificate");
        try
        {
            Assert.False(BrokerCertificateValidator.TryCreate(new MqttOptions { UseTls = true, CaCertificatePath = path }, out _, out var error));
            Assert.Contains(path, error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TryCreate_AllowUntrustedCertificates_IgnoresTheCaPath()
    {
        var options = new MqttOptions { UseTls = true, AllowUntrustedCertificates = true, CaCertificatePath = "/no/such/file.crt" };

        Assert.True(BrokerCertificateValidator.TryCreate(options, out var validator, out var error));
        Assert.Null(error);
        Assert.True(validator.Validate(CreateLeaf(_otherAuthority, Host), null, SystemDoesNotTrustIt, Host).Accepted);
    }
}
