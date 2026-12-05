using System;
using System.Collections.Generic;

namespace Nova;

public sealed class Layer
{
	public string Id { get; set; } = Guid.NewGuid().ToString("N");

	public string Name { get; set; } = "Elemento";

	public string Kind { get; set; } = "Text";

	public string Group { get; set; } = "";

	public double X { get; set; } = 20.0;

	public double Y { get; set; } = 20.0;

	public double Width { get; set; } = 140.0;

	public double Height { get; set; } = 36.0;

	public double Rotation { get; set; }

	public double Opacity { get; set; } = 1.0;

	public bool Visible { get; set; } = true;

	public bool Locked { get; set; }

	public string Text { get; set; } = "Texto";

	public string Color { get; set; } = "#edf2f7";

	public string Fill { get; set; } = "#202b38";

	public string Font { get; set; } = "Segoe UI";

	public double FontSize { get; set; } = 24.0;

	public string Align { get; set; } = "Left";

	public double Stroke { get; set; } = 1.0;

	public double Radius { get; set; } = 4.0;

	public double Shadow { get; set; }

	public string Sensor { get; set; } = "";

	public string Format { get; set; } = "0";

	public string Unit { get; set; } = "";

	public double Maximum { get; set; } = 100.0;

	public string Asset { get; set; } = "";

	public List<Rule> Rules { get; set; } = new List<Rule>();
}
