namespace EquipmentSimulator.Api.Contracts;

public sealed record LoadWaferRequest(string WaferId);

public sealed record StartProcessRequest(string RecipeId, int StepCount, double StepFailureRate = 0.0);
