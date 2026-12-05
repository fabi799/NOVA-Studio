using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Nova;

public static class V2Checks
{
	public static int Run()
	{
		string file = Path.Combine(Store.Root, "v2-checks.txt");
		try
		{
			PerformanceOptions performanceOptions = new PerformanceOptions();
			File.WriteAllText(file, "");
			Check(performanceOptions.Interval("a", "Voltage", gaming: false) == 2000, "voltajes 2s");
			Check(performanceOptions.Interval("a", "Disk", gaming: false) == 60000, "espacio 60s");
			Check(performanceOptions.Interval("a", "StorageTemperature", gaming: false) == 15000, "SSD 15s");
			performanceOptions.Profile = "Ahorro de recursos";
			Check(performanceOptions.Interval("a", "Load", gaming: false) == 2500, "ahorro reduce lecturas");
			performanceOptions.Profile = "Máxima fluidez";
			Check(performanceOptions.Interval("a", "Load", gaming: false) == 500, "fluidez agrupa a 500ms");
			performanceOptions.Profile = "Personalizado";
			performanceOptions.Individual["a"] = 3210;
			Check(performanceOptions.Interval("a", "Load", gaming: false) == 3210, "intervalo individual");
			Check(!LaunchPolicy.RevealExisting(new string[1] { "--startup" }), "inicio duplicado no muestra ventana");
			Check(LaunchPolicy.Hidden(new string[1] { "--startup" }, requested: true), "inicio oculto solicitado");
			Check(LaunchPolicy.RevealExisting(Array.Empty<string>()), "apertura manual restaura ventana");
			Check(LaunchPolicy.ResolvePriority("High", gaming: true, "Ahorro de recursos") == ProcessPriorityClass.High, "prioridad alta permanece en gaming y ahorro");
			Check(LaunchPolicy.ResolvePriority("RealTime", gaming: false, "Equilibrado") != ProcessPriorityClass.RealTime, "sin prioridad tiempo real");
			Check(LaunchPolicy.TaskPriority(ProcessPriorityClass.High) == 1, "tarea arranca con prioridad alta");
			using PresentCapture presentCapture = new PresentCapture();
			presentCapture.Target(12345);
			for (int i = 0; i < 121; i++)
			{
				presentCapture.Accept(12345, 1uL, (double)i * 1000.0 / 60.0);
			}
			(double?, double?) tuple = presentCapture.Read();
			Check(Math.Abs(tuple.Item1.Value - 60.0) < 0.001 && Math.Abs(tuple.Item2.Value - 16.666666666666668) < 0.001, "aritmética ETW aislada");
			Project project = Templates.Hardware("compatibilidad");
			Check(JsonSerializer.Deserialize<Project>(Store.Serialize(project), Store.Json).Version == 1, "proyectos v1 compatibles");
			using Sensors sensors = new Sensors();
			sensors.SetDemand(Array.Empty<string>());
			Renderer renderer = new Renderer();
			RenderTargetBitmap frame = renderer.Render(project, sensors);
			RenderTargetBitmap frame2 = renderer.Render(project, sensors, reuse: true);
			Check(Renderer.Pixels(frame).SequenceEqual(Renderer.Pixels(frame2)), "render reutilizable idéntico");
			return 0;
		}
		catch (Exception ex)
		{
			File.AppendAllText(file, "FAIL " + ex);
			return 1;
		}
		void Check(bool b, string name)
		{
			if (!b)
			{
				throw new Exception(name);
			}
			File.AppendAllText(file, "PASS " + name + "\n");
		}
	}
}
