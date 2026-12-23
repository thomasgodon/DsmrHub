using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DsmrHub.Application.Dashboard;
using DsmrHub.Domain;
using DsmrHub.Infrastructure.Options;
using Microsoft.Azure.Devices.Client;
using Microsoft.Azure.Devices.Provisioning.Client;
using Microsoft.Azure.Devices.Provisioning.Client.Transport;
using Microsoft.Azure.Devices.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DsmrHub.Infrastructure.IotHub;

internal sealed class IotHubDevicesService : IIotHubDevicesService, IOutputStatusProvider
{
    public const string OutputName = "iothub";
    public const string OutputLabel = "IoT Hub";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ILogger<IotHubDevicesService> _logger;
    private readonly List<Device> _deviceClients = new();
    private readonly IotHubOptions _options;

    // How many devices have a client whose last send did not fail. Written where the readings are
    // handled, read by the dashboard's HTTP requests.
    private volatile int _workingDevices;

    public IotHubDevicesService(ILogger<IotHubDevicesService> logger, IOptions<IotHubOptions> iotHubOptions)
    {
        _logger = logger;
        _options = iotHubOptions.Value;
    }

    /// <summary>
    /// For the dashboard. The output is on when at least one device is; it is connected when every
    /// device that is on has a client (it was provisioned) and its last send did not fail. Devices are
    /// provisioned when the first reading arrives, so until then an enabled output is "connecting".
    /// Says nothing about which devices: no id, no scope, no key.
    /// </summary>
    public OutputStatus GetStatus()
    {
        var enabledDevices = _options.IotDevices.Count(device => device.Enabled);
        var connected = enabledDevices > 0 && _workingDevices >= enabledDevices;

        var state = enabledDevices == 0 ? OutputStates.Disabled
            : connected ? OutputStates.Connected
            : OutputStates.Connecting;

        return new OutputStatus(
            OutputName,
            state,
            Enabled: enabledDevices > 0,
            Connected: connected,
            Host: null,
            Port: null,
            LastPublish: null,
            Label: OutputLabel);
    }

    public async Task Send(MeterReading reading, CancellationToken cancellationToken)
    {
        if (_options.IotDevices.Any(m => m.Enabled) is false)
        {
            return;
        }

        await PopulateDeviceList(cancellationToken);

        var serializedResult = JsonSerializer.Serialize(reading, SerializerOptions);

        foreach (var device in _deviceClients)
        {
            if (device.Interval.Elapsed < device.Options.SendInterval)
            {
                continue;
            }

            try
            {
                var message = new Message(Encoding.UTF8.GetBytes(serializedResult))
                {
                    ContentEncoding = Encoding.UTF8.WebName,
                    ContentType = "application/json",
                };

                await device.Client.SendEventAsync(message, cancellationToken);
                _logger.LogTrace("Send to device with id: {deviceId}", device.Options.DeviceId);
                device.Interval.Restart();
                device.LastSendFailed = false;
            }
            catch (Exception e)
            {
                device.LastSendFailed = true;
                _logger.LogError(e, "Could not send message to device {deviceId}", device.Options.DeviceId);
            }
            finally
            {
                ReportWorkingDevices();
            }
        }
    }

    private void ReportWorkingDevices()
        => _workingDevices = _deviceClients.Count(device => device.LastSendFailed is false);

    private async Task PopulateDeviceList(CancellationToken cancellationToken)
    {
        if (_deviceClients.Any())
        {
            return;
        }

        foreach (var optionsIotDevice in _options.IotDevices.Where(m => m.Enabled))
        {
            var client = await CreateDeviceClientAsync(optionsIotDevice, cancellationToken);
            if (client == null)
            {
                continue;
            }

            _deviceClients.Add(new Device(client, optionsIotDevice));
        }

        ReportWorkingDevices();
    }

    /// <summary>One provisioned device: its client, when it last sent, and whether that send worked.</summary>
    private sealed class Device(DeviceClient client, IotDevice options)
    {
        public DeviceClient Client { get; } = client;
        public IotDevice Options { get; } = options;
        public Stopwatch Interval { get; } = Stopwatch.StartNew();
        public bool LastSendFailed { get; set; }
    }

    private async Task<DeviceClient?> CreateDeviceClientAsync(IotDevice options, CancellationToken cancellationToken)
    {
        var underlyingIotHub = await GetUnderlyingIotHub(options, cancellationToken);

        if (underlyingIotHub == null)
        {
            return null;
        }

        var authMethod = new DeviceAuthenticationWithRegistrySymmetricKey(options.DeviceId, options.PrimaryKey);
        var client = DeviceClient.Create(underlyingIotHub, authMethod, TransportType.Amqp);
        if (client == null)
        {
            _logger.LogError("Could not create device {deviceId}", options.DeviceId);
        }
        return client;
    }

    private async Task<string?> GetUnderlyingIotHub(IotDevice options, CancellationToken cancellationToken)
    {
        try
        {
            using var symmetricKeyProvider = new SecurityProviderSymmetricKey(options.DeviceId, options.PrimaryKey, options.SecondaryKey);
            var dps = ProvisioningDeviceClient.Create(options.ProvisioningUri, options.IdScope, symmetricKeyProvider, new ProvisioningTransportHandlerAmqp());
            var registerResult = await dps.RegisterAsync(cancellationToken);
            _logger.LogInformation("New registration succeeded for device {deviceId}", options.DeviceId);
            return registerResult.AssignedHub;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Could not get underlying iot hub");
            return null;
        }
    }
}
