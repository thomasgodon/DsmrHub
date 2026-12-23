using DsmrHub.Infrastructure.Mqtt;
using DsmrHub.Infrastructure.Options;
using Xunit;

namespace DsmrHub.Tests;

public class MqttConfigurationTests
{
    private static MqttOptions Enabled(Action<MqttOptions>? configure = null)
    {
        var options = new MqttOptions { Enabled = true, Host = "mqtt.example.lan" };
        configure?.Invoke(options);
        return options;
    }

    [Fact]
    public void Defaults_AreOn_AndWaitForAHost()
    {
        var options = new MqttOptions();
        var configuration = MqttConfiguration.From(options);

        Assert.True(options.Enabled);
        Assert.Equal(MqttConfigurationState.NotConfigured, configuration.State);
        Assert.False(configuration.IsReady);
        Assert.Null(configuration.Host);
        Assert.Contains("Host", configuration.Error);
    }

    [Fact]
    public void SwitchedOff_IsDisabled()
    {
        var configuration = MqttConfiguration.From(new MqttOptions { Enabled = false });

        Assert.Equal(MqttConfigurationState.Disabled, configuration.State);
        Assert.False(configuration.IsReady);
        Assert.Null(configuration.Error);
        Assert.Empty(configuration.Warnings);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void EnabledWithoutHost_LeavesTheOutputOff(string? host)
    {
        var configuration = MqttConfiguration.From(new MqttOptions { Enabled = true, Host = host });

        Assert.Equal(MqttConfigurationState.NotConfigured, configuration.State);
        Assert.False(configuration.IsReady);
        Assert.Contains("Host", configuration.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("dsmr/hub")]
    [InlineData("dsmr hub")]
    [InlineData("dsmrhub#")]
    public void InvalidTopicPrefix_LeavesTheOutputOff(string prefix)
    {
        var configuration = MqttConfiguration.From(Enabled(o => o.TopicPrefix = prefix));

        Assert.Equal(MqttConfigurationState.NotConfigured, configuration.State);
        Assert.Contains("TopicPrefix", configuration.Error);
    }

    [Fact]
    public void Ready_WithDefaults()
    {
        var configuration = MqttConfiguration.From(Enabled());

        Assert.True(configuration.IsReady);
        Assert.Equal("mqtt.example.lan", configuration.Host);
        Assert.Equal(1883, configuration.Port);
        Assert.Equal("dsmrhub", configuration.ClientId);
        Assert.Equal("dsmrhub/status", configuration.Topics.Status);
        Assert.Null(configuration.CertificateValidator);
        Assert.Empty(configuration.Warnings);
    }

    [Fact]
    public void ClientId_DefaultsToTheTopicPrefix()
    {
        Assert.Equal("dsmrhub_test", MqttConfiguration.From(Enabled(o => o.TopicPrefix = "dsmrhub_test")).ClientId);
        Assert.Equal("my-client", MqttConfiguration.From(Enabled(o => o.ClientId = "my-client")).ClientId);
    }

    [Fact]
    public void Tls_UsesPort8883_AndChecksTheCertificate()
    {
        var configuration = MqttConfiguration.From(Enabled(o => o.UseTls = true));

        Assert.True(configuration.IsReady);
        Assert.Equal(8883, configuration.Port);
        Assert.NotNull(configuration.CertificateValidator);
        Assert.Empty(configuration.Warnings);
    }

    [Fact]
    public void MissingCaFile_LeavesTheOutputOff_InsteadOfConnectingUnchecked()
    {
        var path = Path.Combine(Path.GetTempPath(), $"no-such-ca-{Guid.NewGuid():N}.crt");

        var configuration = MqttConfiguration.From(Enabled(o =>
        {
            o.UseTls = true;
            o.CaCertificatePath = path;
        }));

        Assert.Equal(MqttConfigurationState.NotConfigured, configuration.State);
        Assert.Contains("CaCertificatePath", configuration.Error);
        Assert.Contains(path, configuration.Error);
    }

    [Fact]
    public void PasswordOverPlainMqttToAnotherMachine_Warns_WithoutThePassword()
    {
        var configuration = MqttConfiguration.From(Enabled(o => o.Password = "s3cret-pw"));

        var warning = Assert.Single(configuration.Warnings);
        Assert.Contains("unencrypted", warning);
        Assert.Contains("same host", warning);
        Assert.Contains("UseTls", warning);
        Assert.DoesNotContain("s3cret-pw", warning);
    }

    [Theory]
    [InlineData("localhost", false)]
    [InlineData("host.docker.internal", false)]
    [InlineData("mqtt.example.lan", true)] // with TLS
    public void NoPlaintextWarning_ForOwnMachineOrTls(string host, bool useTls)
    {
        var configuration = MqttConfiguration.From(Enabled(o =>
        {
            o.Host = host;
            o.UseTls = useTls;
            o.Password = "s3cret-pw";
        }));

        Assert.Empty(configuration.Warnings);
    }

    [Fact]
    public void AllowUntrustedCertificates_Warns_AndSaysTheCaPathIsIgnored()
    {
        var configuration = MqttConfiguration.From(Enabled(o =>
        {
            o.UseTls = true;
            o.AllowUntrustedCertificates = true;
            o.CaCertificatePath = "/certs/does-not-matter.crt";
        }));

        Assert.True(configuration.IsReady);
        var warning = Assert.Single(configuration.Warnings);
        Assert.Contains("identity is not verified", warning);
        Assert.Contains("CaCertificatePath is ignored", warning);
    }

    [Fact]
    public void SimulatorWithTheDefaultPrefix_Warns()
    {
        Assert.Single(MqttConfiguration.From(Enabled(o => o.Host = "localhost"), usesSimulator: true).Warnings);
        Assert.Empty(MqttConfiguration.From(Enabled(o =>
        {
            o.Host = "localhost";
            o.TopicPrefix = "dsmrhub_test";
        }), usesSimulator: true).Warnings);
    }
}
