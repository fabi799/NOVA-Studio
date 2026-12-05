using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media.Imaging;

namespace Nova;

public static class Checks
{
	private static int count;

	private static void Assert(bool b, string message)
	{
		if (!b)
		{
			throw new Exception("FAIL: " + message);
		}
		count++;
	}

	public static int Run()
	{
		string root = Store.Root;
		Store.Root = Path.Combine(root, "selftest", "isolated");
		Store.Init();
		try
		{
			Assert(Protocol.Command(197, 0, 0, 319, 479).SequenceEqual(new byte[6] { 0, 0, 4, 253, 223, 197 }), "full-screen bitmap header");
			Assert(Protocol.Rgb565(new byte[12]
			{
				0, 0, 255, 255, 0, 255, 0, 255, 255, 0,
				0, 255
			}, 3, 0, 0, 3, 1).SequenceEqual(new byte[6] { 0, 248, 224, 7, 31, 0 }), "RGB565 little endian red green blue");
			byte[] array = Protocol.Orientation(320, 480, 0);
			Assert(array.Length == 16 && array[5] == 121 && array[6] == 100 && array[7] == 1 && array[8] == 64 && array[9] == 1 && array[10] == 224, "portrait command");
			using Sensors sensors = new Sensors();
			Renderer renderer = new Renderer();
			foreach (Project item in Templates.All())
			{
				Store.Validate(item);
				RenderTargetBitmap renderTargetBitmap = renderer.Render(item, sensors);
				Assert(renderTargetBitmap.PixelWidth == 320 && renderTargetBitmap.PixelHeight == 480, "template dimensions " + item.Name);
				Renderer.Save(renderTargetBitmap, Path.Combine(Store.Root, item.Name + ".png"));
			}
			Project project = Templates.Hardware("Prueba");
			Store.Save(project, Path.Combine(Store.Projects, "test.json"));
			Assert(Store.Load(Path.Combine(Store.Projects, "test.json")).Layers.Count == project.Layers.Count, "JSON roundtrip");
			History history = new History();
			history.Push(project);
			project.Name = "Editado";
			project = history.Undo(project);
			Assert(project.Name == "Prueba", "undo");
			project = history.Redo(project);
			Assert(project.Name == "Editado", "redo");
			string text = (project.BackgroundAsset = Store.AddAsset(Path.Combine(Store.Root, "Hardware esencial.png")));
			string path = Path.Combine(Store.Root, "test.nova");
			if (File.Exists(path))
			{
				File.Delete(path);
			}
			Store.Export(project, path);
			Project project2 = Store.Import(path);
			Assert(project2.BackgroundAsset != text && File.ReadAllBytes(Store.Resolve(project2.BackgroundAsset)).SequenceEqual(File.ReadAllBytes(Store.Resolve(text))), "portable resource roundtrip with isolated assets");
			(BitmapSource[], int[]) tuple = GifFrames.Decode(Store.Resolve("nova-ambient.gif"));
			Assert(tuple.Item1.Length == 4 && tuple.Item2.All((int d) => d == 1000), "GIF frames and timing");
			Assert(!Renderer.Pixels(tuple.Item1[0]).SequenceEqual(Renderer.Pixels(tuple.Item1[3])), "GIF frames differ");
			bool b = false;
			try
			{
				Store.Resolve("../evil.png");
			}
			catch (InvalidDataException)
			{
				b = true;
			}
			Assert(b, "asset traversal blocked");
			b = false;
			try
			{
				Store.Validate(new Project
				{
					Width = 999
				});
			}
			catch (InvalidDataException)
			{
				b = true;
			}
			Assert(b, "invalid resolution blocked");
			Store.Atomic(Path.Combine(Store.Root, "atomic.json"), "one");
			Store.Atomic(Path.Combine(Store.Root, "atomic.json"), "two");
			Assert(File.ReadAllText(Path.Combine(Store.Root, "atomic.json.bak")) == "one", "atomic backup");
			File.WriteAllText(Path.Combine(root, "selftest", "checks.txt"), $"PASS {count} assertions\n{DateTime.Now:s}\nNo USB writes performed by selftest.\n");
			return 0;
		}
		catch (Exception ex3)
		{
			Directory.CreateDirectory(Path.Combine(root, "selftest"));
			File.WriteAllText(Path.Combine(root, "selftest", "checks.txt"), ex3.ToString());
			return 1;
		}
		finally
		{
			Store.Root = root;
		}
	}

	public static int DeviceTest()
	{
		using Sensors sensors = new Sensors();
		sensors.Start(board: false);
		Thread.Sleep(5000);
		using Device device = new Device(new Preferences
		{
			Simulation = false
		});
		Project project = Templates.Hardware("NOVA Studio");
		Renderer renderer = new Renderer();
		sensors.SetDemand(project.Layers.Select((Layer l) => l.Sensor));
		for (int num = 0; num < 5; num++)
		{
			if (num == 2)
			{
				device.Reconnect();
			}
			RenderTargetBitmap frame = renderer.Render(project, sensors);
			device.Submit(Renderer.Pixels(frame), 320, 480);
			Thread.Sleep(1200);
		}
		File.WriteAllText(Path.Combine(Store.Root, "device-test.json"), Store.Serialize(new
		{
			Status = device.Status,
			FramesSent = device.FramesSent,
			BytesSent = device.BytesSent,
			Verified = "USB writes only; physical appearance requires observation"
		}));
		return (device.FramesSent <= 0) ? 1 : 0;
	}

	public static int Probe()
	{
		using Sensors sensors = new Sensors();
		sensors.SetDemand(Array.Empty<string>(), includeAll: true);
		sensors.Start(board: false);
		Thread.Sleep(7000);
		string port = null;
		string error = "";
		try
		{
			port = Protocol.Detect();
		}
		catch (Exception ex)
		{
			error = ex.Message;
		}
		File.WriteAllText(Path.Combine(Store.Root, "probe.json"), Store.Serialize(new
		{
			Port = port,
			Error = error,
			SensorStatus = sensors.Status,
			Readings = sensors.Snapshot
		}));
		return 0;
	}

	public static int Benchmark(string[] args)
	{
		int num = 30;
		int num2 = Array.IndexOf(args, "--seconds");
		if (num2 >= 0 && num2 + 1 < args.Length)
		{
			num = int.Parse(args[num2 + 1]);
		}
		using Sensors sensors = new Sensors();
		sensors.Start(board: false);
		Thread.Sleep(4000);
		Renderer renderer = new Renderer();
		Project project = Templates.Hardware("Benchmark");
		sensors.SetDemand(project.Layers.Select((Layer l) => l.Sensor));
		Process currentProcess = Process.GetCurrentProcess();
		TimeSpan totalProcessorTime = currentProcess.TotalProcessorTime;
		Stopwatch stopwatch = Stopwatch.StartNew();
		long num3 = 0L;
		int num4 = 0;
		while (stopwatch.Elapsed.TotalSeconds < (double)num)
		{
			Stopwatch stopwatch2 = Stopwatch.StartNew();
			Protocol.Rgb565(Renderer.Pixels(renderer.Render(project, sensors)), 320, 0, 0, 320, 480);
			num3 += stopwatch2.ElapsedTicks;
			num4++;
			Thread.Sleep(1000);
		}
		currentProcess.Refresh();
		double totalMilliseconds = (currentProcess.TotalProcessorTime - totalProcessorTime).TotalMilliseconds;
		var o = new
		{
			Seconds = stopwatch.Elapsed.TotalSeconds,
			LogicalProcessors = Environment.ProcessorCount,
			CpuPercentMachine = 100.0 * totalMilliseconds / stopwatch.Elapsed.TotalMilliseconds / (double)Environment.ProcessorCount,
			CpuPercentOneCore = 100.0 * totalMilliseconds / stopwatch.Elapsed.TotalMilliseconds,
			WorkingSetMiB = (double)currentProcess.WorkingSet64 / 1048576.0,
			AverageRenderAndEncodeMs = (double)num3 * 1000.0 / (double)Stopwatch.Frequency / (double)num4,
			Frames = num4,
			Profile = "320x480, sensors 1Hz, render+RGB565 1Hz, no GUI, no USB",
			SensorStatus = sensors.Status
		};
		File.WriteAllText(Path.Combine(Store.Root, "benchmark.json"), Store.Serialize(o));
		return 0;
	}
}
