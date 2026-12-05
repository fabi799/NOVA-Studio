namespace Nova;

public sealed record Reading(string Id, string Name, string Device, string Type, string Unit, double? Value)
{
	public long SampledTick { get; init; }

	public string State { get; init; } = "Sin muestrear";
}
