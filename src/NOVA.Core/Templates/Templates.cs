using System.Collections.Generic;

namespace Nova;

public static class Templates
{
	private static Layer Text(string text, double x, double y, double w, double size, string color = "#eaf0f5")
	{
		return new Layer
		{
			Name = text,
			Kind = "Text",
			Text = text,
			X = x,
			Y = y,
			Width = w,
			Height = size + 12.0,
			FontSize = size,
			Color = color
		};
	}

	private static Layer Value(string title, string id, string unit, double x, double y, double w = 130.0)
	{
		return new Layer
		{
			Name = title,
			Kind = "Sensor",
			Sensor = id,
			Unit = unit,
			Format = "0",
			X = x,
			Y = y,
			Width = w,
			Height = 38.0,
			FontSize = 27.0,
			Rules = new List<Rule>()
		};
	}

	public static Project Hardware(string name, bool advanced = false, string style = "normal")
	{
		Project project = new Project
		{
			Name = name,
			Background = ((style == "retro") ? "#14190f" : "#111820")
		};
		string color;
		if (style == "retro")
		{
			color = "#bbc990";
		}
		else
		{
			color = ((style == "future") ? "#90b9cc" : "#9bbdc7");
		}
		project.Layers.Add(Text("NOVA / HARDWARE", 18.0, 12.0, 285.0, 12.0, color));
		project.Layers.Add(new Layer
		{
			Name = "Separador",
			Kind = "Line",
			X = 18.0,
			Y = 42.0,
			Width = 284.0,
			Height = 1.0,
			Color = "#34404d"
		});
		project.Layers.Add(Text("PROCESADOR", 18.0, 52.0, 280.0, 11.0, color));
		AddMetric(project, "Carga", "cpu.load", "%", 18.0, 77.0);
		AddMetric(project, "Consumo", "cpu.power", "W", 168.0, 77.0);
		AddMetric(project, "Temperatura", "cpu.temp", "°C", 18.0, 142.0);
		project.Layers.Add(new Layer
		{
			Name = "Carga CPU",
			Kind = "Bar",
			Sensor = "cpu.load",
			X = 168.0,
			Y = 168.0,
			Width = 130.0,
			Height = 7.0,
			Color = color,
			Fill = "#27333c",
			Stroke = 0.0
		});
		project.Layers.Add(Text("TARJETA GRÁFICA", 18.0, 207.0, 280.0, 11.0, color));
		AddMetric(project, "Núcleo", "gpu.clock", "MHz", 18.0, 231.0);
		AddMetric(project, "Voltaje", "gpu.voltage", "V", 168.0, 231.0);
		List<Layer> layers = project.Layers;
		layers[layers.Count - 1].Format = "0.000";
		AddMetric(project, "Consumo", "gpu.power", "W", 18.0, 295.0);
		AddMetric(project, "Carga", "gpu.load", "%", 168.0, 295.0);
		AddMetric(project, "VRAM usada", "gpu.vram", "MB", 18.0, 359.0);
		AddMetric(project, "RAM usada", "system.ram.used", "GB", 168.0, 359.0);
		project.Layers.Add(Text("OCUPACIÓN RAM", 18.0, 426.0, 190.0, 10.0, color));
		project.Layers.Add(new Layer
		{
			Name = "RAM porcentaje",
			Kind = "Sensor",
			Sensor = "system.ram.load",
			Unit = "%",
			X = 233.0,
			Y = 419.0,
			Width = 68.0,
			Height = 28.0,
			FontSize = 18.0,
			Align = "Right"
		});
		project.Layers.Add(new Layer
		{
			Name = "Barra RAM",
			Kind = "Bar",
			Sensor = "system.ram.load",
			X = 18.0,
			Y = 455.0,
			Width = 284.0,
			Height = 5.0,
			Color = color,
			Fill = "#27333c"
		});
		if (style == "retro")
		{
			foreach (Layer layer2 in project.Layers)
			{
				layer2.Font = "Consolas";
				if (layer2.Kind == "Sensor")
				{
					layer2.Color = color;
				}
			}
		}
		if (style == "future")
		{
			foreach (Layer layer3 in project.Layers)
			{
				if (layer3.Kind == "Sensor")
				{
					layer3.Rules = new List<Rule>
					{
						new Rule
						{
							Above = 75.0,
							Color = "#d9a967"
						},
						new Rule
						{
							Above = 90.0,
							Color = "#e77d75"
						}
					};
				}
			}
		}
		if (advanced)
		{
			project.Layers.Clear();
			project.Layers.Add(Text("HARDWARE / DETALLE", 16.0, 10.0, 290.0, 13.0, color));
			string[] array = new string[11]
			{
				"cpu.load", "cpu.temp", "cpu.power", "gpu.clock", "gpu.voltage", "gpu.power", "gpu.load", "gpu.vram", "system.ram.used", "system.ram.load",
				"system.uptime"
			};
			string[] array2 = new string[11]
			{
				"CPU carga", "CPU temperatura", "CPU consumo", "GPU núcleo", "GPU voltaje", "GPU consumo", "GPU carga", "VRAM", "RAM usada", "RAM carga",
				"Tiempo activo"
			};
			string[] array3 = new string[11]
			{
				"%", "°C", "W", "MHz", "V", "W", "%", "MB", "GB", "%",
				"h"
			};
			for (int i = 0; i < array.Length; i++)
			{
				project.Layers.Add(Text(array2[i], 16.0, 45 + i * 36, 150.0, 12.0, "#a5b4c2"));
				Layer layer = Value(array2[i], array[i], array3[i], 166.0, 39 + i * 36, 140.0);
				layer.FontSize = 18.0;
				layer.Align = "Right";
				layer.Format = (array[i].Contains("voltage") ? "0.000" : "0");
				project.Layers.Add(layer);
			}
		}
		return project;
	}

	private static void AddMetric(Project p, string title, string id, string unit, double x, double y)
	{
		p.Layers.Add(Text(title.ToUpperInvariant(), x, y, 135.0, 9.0, "#99aaba"));
		Layer layer = Value(title, id, unit, x, y + 17.0);
		if (id.EndsWith("temp"))
		{
			layer.Rules = new List<Rule>
			{
				new Rule
				{
					Above = 60.0,
					Color = "#d6a161"
				},
				new Rule
				{
					Above = 75.0,
					Color = "#e2766e"
				}
			};
		}
		p.Layers.Add(layer);
	}

	public static IEnumerable<Project> All()
	{
		yield return Hardware("Hardware esencial");
		yield return Hardware("Hardware avanzado", advanced: true);
		yield return Hardware("Terminal retro", advanced: false, "retro");
		yield return Hardware("Precisión", advanced: false, "future");
		yield return new Project
		{
			Name = "Reloj sereno",
			Layers = new List<Layer>
			{
				new Layer
				{
					Name = "Reloj",
					Kind = "Clock",
					Text = "HH:mm",
					X = 20.0,
					Y = 175.0,
					Width = 280.0,
					Height = 85.0,
					FontSize = 70.0,
					Align = "Center"
				},
				new Layer
				{
					Name = "Fecha",
					Kind = "Clock",
					Text = "dddd, d MMMM",
					X = 20.0,
					Y = 272.0,
					Width = 280.0,
					Height = 40.0,
					FontSize = 16.0,
					Align = "Center",
					Color = "#96aaba"
				},
				new Layer
				{
					Name = "Esfera",
					Kind = "Analog",
					X = 120.0,
					Y = 65.0,
					Width = 80.0,
					Height = 80.0,
					Stroke = 1.0,
					Fill = "#111820",
					Color = "#96aaba"
				}
			}
		};
		Project project = Hardware("Fondo animado");
		AnimatedBackground.Create();
		project.BackgroundAsset = "nova-ambient.gif";
		project.Background = "#17232d";
		project.Layers.Insert(0, new Layer
		{
			Name = "Reloj de segundos",
			Kind = "Clock",
			Text = "HH:mm:ss",
			X = 211.0,
			Y = 5.0,
			Width = 90.0,
			Height = 24.0,
			FontSize = 11.0,
			Align = "Right"
		});
		yield return project;
	}
}
