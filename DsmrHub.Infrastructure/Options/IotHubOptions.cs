namespace DsmrHub.Infrastructure.Options;

public sealed class IotHubOptions
{
    /// <summary>Empty when the section is absent, so the hub runs without it.</summary>
    public List<IotDevice> IotDevices { get; set; } = new();
}

public sealed class IotDevice
{
    public bool Enabled { get; set; }
    public string IdScope { get; set; } = default!;
    public string DeviceId { get; set; } = default!;
    public string PrimaryKey { get; set; } = default!;
    public string SecondaryKey { get; set; } = default!;
    public string ProvisioningUri { get; set; } = default!;
    public TimeSpan SendInterval { get; set; } = TimeSpan.FromMinutes(1);
}
