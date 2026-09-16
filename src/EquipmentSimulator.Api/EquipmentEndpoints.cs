using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Process;

namespace EquipmentSimulator.Api;

/// <summary>
/// Maps the REST control surface for the wafer handling robot. Every
/// endpoint delegates directly to the <see cref="WaferHandlingRobot"/>
/// singleton and translates its exceptions into the appropriate HTTP status:
/// 409 Conflict for a precondition/state-machine rejection (the equipment
/// refused the command), 400 Bad Request for invalid input.
/// </summary>
public static class EquipmentEndpoints
{
    public static RouteGroupBuilder MapEquipmentEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/equipment").WithTags("Equipment");

        group.MapGet("/status", (WaferHandlingRobot robot) =>
            Results.Ok(EquipmentStatusResponse.From(robot)));

        group.MapGet("/log", (WaferHandlingRobot robot) =>
            Results.Ok(robot.GetLog().Select(LogEntryResponse.From).ToList()));

        group.MapPost("/initialize", (WaferHandlingRobot robot) =>
            Execute(robot, robot.Initialize));

        group.MapPost("/initialize/begin", (WaferHandlingRobot robot) =>
            Execute(robot, robot.BeginInitialize));

        group.MapPost("/initialize/complete", (WaferHandlingRobot robot) =>
            Execute(robot, robot.CompleteInitialize));

        group.MapPost("/wafer/load", (WaferHandlingRobot robot, LoadWaferRequest request) =>
            Execute(robot, () => robot.LoadWafer(request.WaferId)));

        group.MapPost("/wafer/unload", (WaferHandlingRobot robot) =>
            Execute(robot, robot.UnloadWafer));

        group.MapPost("/process/start", (WaferHandlingRobot robot, StartProcessRequest request) =>
            Execute(robot, () => robot.StartProcess(ToRecipe(request))));

        group.MapPost("/process/step", (WaferHandlingRobot robot) =>
            ExecuteWithResult(robot.ExecuteNextStep));

        group.MapPost("/process/run", (WaferHandlingRobot robot, StartProcessRequest request) =>
            ExecuteWithResult(() => robot.RunProcessToCompletion(ToRecipe(request))));

        group.MapPost("/process/pause", (WaferHandlingRobot robot) =>
            Execute(robot, robot.Pause));

        group.MapPost("/process/resume", (WaferHandlingRobot robot) =>
            Execute(robot, robot.Resume));

        group.MapPost("/process/stop", (WaferHandlingRobot robot) =>
            Execute(robot, robot.StopProcess));

        group.MapPost("/diagnostics", (WaferHandlingRobot robot) =>
            ExecuteWithResult(() => DiagnosticsResponse.From(robot.RunDiagnostics())));

        group.MapPost("/maintenance/begin", (WaferHandlingRobot robot) =>
            Execute(robot, robot.BeginMaintenance));

        group.MapPost("/maintenance/complete", (WaferHandlingRobot robot) =>
            Execute(robot, robot.CompleteMaintenance));

        group.MapPost("/emergency-stop", (WaferHandlingRobot robot) =>
            Execute(robot, robot.EmergencyStop));

        return group;
    }

    private static ProcessRecipe ToRecipe(StartProcessRequest request) =>
        new(request.RecipeId, request.StepCount, request.StepFailureRate);

    /// <summary>Runs a void equipment operation, returning the resulting status on success.</summary>
    private static IResult Execute(WaferHandlingRobot robot, Action operation)
    {
        try
        {
            operation();
            return Results.Ok(EquipmentStatusResponse.From(robot));
        }
        catch (Exception ex) when (ex is EquipmentPreconditionException or InvalidStateTransitionException)
        {
            return Results.Conflict(new ErrorResponse(ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse(ex.Message));
        }
    }

    /// <summary>Runs an equipment operation that returns a value, wrapping it as the response body.</summary>
    private static IResult ExecuteWithResult<T>(Func<T> operation)
    {
        try
        {
            return Results.Ok(operation());
        }
        catch (Exception ex) when (ex is EquipmentPreconditionException or InvalidStateTransitionException)
        {
            return Results.Conflict(new ErrorResponse(ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse(ex.Message));
        }
    }
}
