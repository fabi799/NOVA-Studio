namespace Nova;

public sealed record Reading(string Id, string Name, string Device, string Type, string Unit, double? Value)
{
	public long SampledTick { get; init; }

	public long LastValidTick { get; init; }

	public bool IsStaleValue { get; init; }

	public string State { get; init; } = "Sin muestrear";

	public int AgeSeconds(long nowTick)
		=> (LastValidTick > 0 && nowTick >= LastValidTick) ? (int)((nowTick - LastValidTick) / 1000L) : 0;
}
