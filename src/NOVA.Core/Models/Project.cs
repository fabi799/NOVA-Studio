using System.Collections.Generic;

namespace Nova;

public sealed class Project
{
	public int Version { get; set; } = 1;

	public string Name { get; set; } = "Sin título";

	public int Width { get; set; } = 320;

	public int Height { get; set; } = 480;

	public string Background { get; set; } = "#10161f";

	public string BackgroundAsset { get; set; } = "";

	public double RefreshHz { get; set; } = 1.0;

	public List<Layer> Layers { get; set; } = new List<Layer>();
}
