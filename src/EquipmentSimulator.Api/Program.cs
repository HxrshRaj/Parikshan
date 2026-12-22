using EquipmentSimulator.Api;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Random;
using EquipmentSimulator.Core.Recipes;
using EquipmentSimulator.Protocols;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// The equipment is modeled as a single physical device: one singleton
// instance shared across all requests, matching how a real controller
// process owns exactly one connection to the hardware it drives.
builder.Services.AddSingleton<IRandomSource>(new SystemRandomSource());
builder.Services.AddSingleton(EquipmentOptions.Default);
builder.Services.AddSingleton<WaferHandlingRobot>();

// Change-controlled recipes, live sensor tags, and the one command path every
// industrial protocol (OPC UA, Modbus TCP, SECS/GEM over HSMS) goes through.
builder.Services.AddSingleton(_ => RecipeSeed.CreateDefault());
builder.Services.AddSingleton(sp => new SensorSampler(sp.GetRequiredService<EquipmentOptions>()));
builder.Services.AddSingleton<EquipmentCommandGateway>();
builder.Services.AddSingleton(sp =>
    sp.GetRequiredService<IConfiguration>().GetSection("Protocols").Get<ProtocolOptions>() ?? new ProtocolOptions());
builder.Services.AddHostedService<ProtocolHostedService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapEquipmentEndpoints();
app.MapRecipeEndpoints();

app.Run();

/// <summary>Exposed so WebApplicationFactory&lt;Program&gt; in the integration test project can host this app in-process.</summary>
public partial class Program
{
}
