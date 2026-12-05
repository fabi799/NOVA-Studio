namespace Nova;

public sealed class Preferences
{
	public bool Light { get; set; }

	public bool Simulation { get; set; } = true;

	public bool Reconnect { get; set; } = true;

	public bool ToTray { get; set; } = true;

	public string Port { get; set; } = "AUTO";

	public int Brightness { get; set; } = 55;

	public int Orientation { get; set; }

	public int SensorMs { get; set; } = 1000;

	public int FrameMs { get; set; } = 1000;

	public bool Motherboard { get; set; }

	public bool AutoStart { get; set; }
}
