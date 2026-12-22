using EquipmentSimulator.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EquipmentSimulator.IntegrationTests.Support;

/// <summary>
/// Hosts the real API in-process for end-to-end testing, with the ability to
/// swap in a fixed <see cref="EquipmentOptions"/> so a test can force a
/// deterministic outcome (e.g. InitializationFailureRate = 0 so setup steps
/// never spuriously fail, or a sensor profile that is guaranteed out of
/// range) without touching production code. Each test constructs its own
/// factory instance so the equipment singleton never leaks state between
/// tests.
/// </summary>
public sealed class EquipmentApiFactory : WebApplicationFactory<Program>
{
    public EquipmentOptions? OptionsOverride { get; init; }

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        // Protocol listeners bind fixed TCP ports; the REST suites run many hosts in
        // parallel, so they are off here and tested on free ports in ProtocolTests.
        builder.UseSetting("Protocols:Enabled", "false");

        if (OptionsOverride is not null)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<EquipmentOptions>();
                services.AddSingleton(OptionsOverride);
            });
        }
    }
}
