using EquipmentSimulator.Api;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Random;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// The equipment is modeled as a single physical device: one singleton
// instance shared across all requests, matching how a real controller
// process owns exactly one connection to the hardware it drives.
builder.Services.AddSingleton<IRandomSource>(new SystemRandomSource());
builder.Services.AddSingleton(EquipmentOptions.Default);
builder.Services.AddSingleton<WaferHandlingRobot>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapEquipmentEndpoints();

app.Run();

/// <summary>Exposed so WebApplicationFactory&lt;Program&gt; in the integration test project can host this app in-process.</summary>
public partial class Program
{
}
