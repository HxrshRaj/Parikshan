using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.Core.Recipes;
using EquipmentSimulator.Protocols;

namespace EquipmentSimulator.Api;

/// <summary>
/// Recipe change management over REST: submit a new version, approve or
/// reject it (two-person rule), diff versions, roll back, read the
/// hash-chained audit trail, and run the approved active version.
/// 404 for an unknown recipe/version, 409 when a change-control rule refuses,
/// 400 for invalid input.
/// </summary>
public static class RecipeEndpoints
{
    public static RouteGroupBuilder MapRecipeEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/recipes").WithTags("Recipes");

        group.MapGet("/", (RecipeStore store) => Results.Ok(store.RecipeIds.Select(id =>
        {
            var active = store.GetActive(id);
            return new RecipeSummaryResponse(id, active?.Version, active?.Checksum, store.History(id).Count);
        }).ToList()));

        group.MapGet("/audit", (RecipeStore store) =>
        {
            var entries = store.AuditEntries;
            var broken = AuditTrail.Verify(entries);
            return Results.Ok(new AuditTrailResponse(broken is null, broken, entries));
        });

        group.MapGet("/{recipeId}/versions", (RecipeStore store, string recipeId) =>
            Guard(() => Results.Ok(store.History(recipeId).Select(RecipeVersionResponse.From).ToList())));

        group.MapGet("/{recipeId}/versions/{version:int}", (RecipeStore store, string recipeId, int version) =>
            Guard(() => Results.Ok(RecipeVersionResponse.From(store.GetVersion(recipeId, version)))));

        group.MapPost("/{recipeId}/versions", (RecipeStore store, string recipeId, SubmitRecipeRequest request) =>
            Guard(() =>
            {
                var v = store.Submit(recipeId, new RecipeContent(request.StepCount, request.StepFailureRate, request.Setpoints), request.Author, request.ChangeReason);
                return Results.Created($"/api/recipes/{recipeId}/versions/{v.Version}", RecipeVersionResponse.From(v));
            }));

        group.MapPost("/{recipeId}/versions/{version:int}/approve", (RecipeStore store, string recipeId, int version, ReviewRequest request) =>
            Guard(() => Results.Ok(RecipeVersionResponse.From(store.Approve(recipeId, version, request.Reviewer, request.Comment)))));

        group.MapPost("/{recipeId}/versions/{version:int}/reject", (RecipeStore store, string recipeId, int version, ReviewRequest request) =>
            Guard(() => Results.Ok(RecipeVersionResponse.From(store.Reject(recipeId, version, request.Reviewer, request.Comment ?? string.Empty)))));

        group.MapPost("/{recipeId}/rollback", (RecipeStore store, string recipeId, RollbackRequest request) =>
            Guard(() => Results.Ok(RecipeVersionResponse.From(store.Rollback(recipeId, request.ToVersion, request.Actor, request.Reason)))));

        group.MapGet("/{recipeId}/diff", (RecipeStore store, string recipeId, int from, int to) =>
            Guard(() => Results.Ok(store.Diff(recipeId, from, to))));

        group.MapPost("/{recipeId}/run", (EquipmentCommandGateway gateway, string recipeId) =>
        {
            var result = gateway.Execute("RUN", new Dictionary<string, string> { ["RECIPEID"] = recipeId });
            var body = new CommandResponse(result.Ack.ToString(), result.Message);
            return result.Ack switch
            {
                CommandAck.Ok => Results.Ok(body),
                CommandAck.CannotPerformNow => Results.Conflict(body),
                _ => Results.BadRequest(body)
            };
        });

        return group;
    }

    private static IResult Guard(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new ErrorResponse(ex.Message));
        }
        catch (RecipeChangeException ex)
        {
            return Results.Conflict(new ErrorResponse(ex.Message));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse(ex.Message));
        }
    }
}
