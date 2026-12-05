using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibreHardwareMonitor.Hardware;

namespace Nova;

public static class QaChecks
{
	internal sealed class FakePort : IScreenPort, IDisposable
	{
		public bool Disposed;

		public int DelayMs;

		public Action? BeforeWrite;

		public bool IsOpen { get; private set; }

		public void Open()
		{
			IsOpen = true;
		}

		public void Write(byte[] data, int offset, int count)
		{
			if (!IsOpen)
			{
				throw new IOException("Puerto falso cerrado");
			}
			BeforeWrite?.Invoke();
			if (DelayMs > 0)
			{
				Thread.Sleep(DelayMs);
			}
		}

		public void Dispose()
		{
			IsOpen = false;
			Disposed = true;
		}
	}

	public class HardwareFault : DispatchProxy
	{
		public bool Fail;

		public int Updates;

		protected override object? Invoke(MethodInfo? method, object?[]? args)
		{
			if (method.Name == "Update")
			{
				Updates++;
				if (Fail)
				{
					throw new IOException("Sensor sin respuesta (fallo controlado)");
				}
				return null;
			}
			if (method.Name == "get_HardwareType")
			{
				return HardwareType.Cpu;
			}
			throw new NotSupportedException(method.Name);
		}
	}

	public class SensorValue : DispatchProxy
	{
		public float? Value = 42f;

		protected override object? Invoke(MethodInfo? method, object?[]? args)
		{
			string name = method.Name;
			if (!(name == "get_Value"))
			{
				if (name == "get_SensorType")
				{
					return SensorType.Temperature;
				}
				throw new NotSupportedException(method.Name);
			}
			return Value;
		}
	}

	private static readonly List<object> results = new List<object>();

	private static void Check(string name, Action test)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			test();
			results.Add(new
			{
				Name = name,
				Passed = true,
				Milliseconds = stopwatch.Elapsed.TotalMilliseconds,
				Error = ""
			});
		}
		catch (Exception ex)
		{
			results.Add(new
			{
				Name = name,
				Passed = false,
				Milliseconds = stopwatch.Elapsed.TotalMilliseconds,
				Error = ex.ToString()
			});
		}
	}

	private static void Require(bool result, string message = "Resultado inesperado")
	{
		if (!result)
		{
			throw new Exception(message);
		}
	}

	private static void Reject(Action action)
	{
		try
		{
			action();
		}
		catch (Exception ex) when ((ex is InvalidDataException || ex is ArgumentException || ex is JsonException || ex is NotSupportedException) ? true : false)
		{
			return;
		}
		throw new Exception("Se aceptó un archivo o valor inválido.");
	}

	private static void Until(Func<bool> condition, int milliseconds = 5000)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		while (!condition())
		{
			if (stopwatch.ElapsedMilliseconds > milliseconds)
			{
				throw new TimeoutException("La condición de prueba no se cumplió.");
			}
			Thread.Sleep(20);
		}
	}

	public static int Run()
	{
		string root = Store.Root;
		string folder = Path.Combine(root, "qa-checks-" + Guid.NewGuid().ToString("N"));
		Store.Root = folder;
		Store.Init();
		results.Clear();
		try
		{
			string[] array = new string[8] { "../x.png", "C:x.png", "..", ".", "x\\a.png", "x.png:", "x.png.", "x.png " };
			foreach (string value in array)
			{
				Check("Rechazo ruta " + value, () =>
				{
					Reject(() =>
					{
						Store.Resolve(value);
					});
				});
			}
			Check("Capas nulas", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = null
					});
				});
			});
			Check("Capa nula", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = new List<Layer> { null }
					});
				});
			});
			Check("IDs duplicados", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = new List<Layer>
						{
							new Layer
							{
								Id = "same"
							},
							new Layer
							{
								Id = "same"
							}
						}
					});
				});
			});
			array = new string[6] { "Maximum", "Stroke", "Radius", "Shadow", "Rotation", "Width" };
			foreach (string field in array)
			{
				Check("NaN " + field, () =>
				{
					Layer l = new Layer();
					typeof(Layer).GetProperty(field).SetValue(l, double.NaN);
					Reject(() =>
					{
						Store.Validate(new Project
						{
							Layers = new List<Layer> { l }
						});
					});
				});
			}
			Check("Reglas nulas", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = new List<Layer>
						{
							new Layer
							{
								Rules = null
							}
						}
					});
				});
			});
			Check("Regla infinita", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = new List<Layer>
						{
							new Layer
							{
								Rules = new List<Rule>
								{
									new Rule
									{
										Above = double.PositiveInfinity
									}
								}
							}
						}
					});
				});
			});
			Check("Color inválido", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Background = "papaya-invalida"
					});
				});
			});
			Check("Tipo desconocido", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = new List<Layer>
						{
							new Layer
							{
								Kind = "Script"
							}
						}
					});
				});
			});
			Check("Fuente remota bloqueada", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Layers = new List<Layer>
						{
							new Layer
							{
								Font = "https://example.com/font.ttf#Font"
							}
						}
					});
				});
			});
			Check("Versión futura rechazada sin modificarla", () =>
			{
				Reject(() =>
				{
					Store.Validate(new Project
					{
						Version = 2
					});
				});
			});
			Check("Compatibilidad JSON v1 de todas las plantillas", () =>
			{
				foreach (Project item in Templates.All())
				{
					Project project = JsonSerializer.Deserialize<Project>(Store.Serialize(item), Store.Json);
					Store.Validate(project);
					Require(project.Version == 1 && project.Layers.Count == item.Layers.Count);
				}
			});
			Check("Historial combinado y rama nueva", () =>
			{
				Project project = new Project();
				History history = new History();
				history.Push(project);
				project.Layers.Add(new Layer());
				history.Push(project);
				project.Layers[0].Rotation = 45.0;
				project = history.Undo(project);
				Require(project.Layers[0].Rotation == 0.0);
				project = history.Redo(project);
				Require(project.Layers[0].Rotation == 45.0);
				project = history.Undo(project);
				history.Push(project);
				project.Name = "otra rama";
				Require(history.Redo(project).Name == "otra rama");
			});
			Check("Límite 100 acciones de historial", () =>
			{
				Project project = new Project();
				History history = new History();
				for (int j = 0; j < 120; j++)
				{
					history.Push(project);
					project.Name = j.ToString();
				}
				for (int k = 0; k < 110; k++)
				{
					project = history.Undo(project);
				}
				Require(project.Name == "19");
			});
			Check("Copias mantienen grupos aislados", () =>
			{
				Layer[] array2 = new Layer[2]
				{
					new Layer
					{
						Group = "old",
						X = 3.0
					},
					new Layer
					{
						Group = "old",
						X = 21.0
					}
				};
				List<Layer> list = LayerCommands.Copies(array2, 8.0);
				Require(list[0].Group == list[1].Group && list[0].Group != "old" && list[0].Id != array2[0].Id && list[1].X - list[0].X == 18.0);
			});
			Check("Reordenación selección contigua en límite", () =>
			{
				Project project = new Project
				{
					Layers = new List<Layer>
					{
						new Layer
						{
							Name = "a"
						},
						new Layer
						{
							Name = "b"
						},
						new Layer
						{
							Name = "c"
						}
					}
				};
				HashSet<string> selected = (from l in project.Layers.Skip(1)
					select l.Id).ToHashSet();
				LayerCommands.Reorder(project, selected, 1);
				Require(string.Join("", project.Layers.Select((Layer l) => l.Name)) == "abc");
				LayerCommands.Reorder(project, selected, -1);
				Require(string.Join("", project.Layers.Select((Layer l) => l.Name)) == "bca");
			});
			Check("Reordenación respeta capa bloqueada", () =>
			{
				Project project = new Project
				{
					Layers = new List<Layer>
					{
						new Layer
						{
							Locked = true
						},
						new Layer()
					}
				};
				string id = project.Layers[0].Id;
				LayerCommands.Reorder(project, new HashSet<string> { id }, 1);
				Require(project.Layers[0].Id == id);
			});
			Check("Redimensionar rotación conserva anclaje", () =>
			{
				Layer layer = new Layer
				{
					X = 32.0,
					Y = 80.0,
					Width = 100.0,
					Height = 40.0,
					Rotation = 37.0
				};
				Layer layer2 = Store.Clone(layer);
				LayerCommands.Resize(layer2, layer, 135.0, 74.0);
				Require((Corner(layer) - Corner(layer2)).Length < 1E-05);
			});
			Check("Atajos personalizados y conflictos", () =>
			{
				Dictionary<string, string> map = new Dictionary<string, string>(KeyboardCommands.Defaults) { ["Cortar"] = "Ctrl+Shift+X" };
				KeyboardCommands.Validate(map);
				map["Copiar"] = map["Cortar"];
				Reject(() =>
				{
					KeyboardCommands.Validate(map);
				});
			});
			Check("Config corrupta recupera .bak", () =>
			{
				string path = Path.Combine(folder, "performance.json");
				Store.Atomic(path, Store.Serialize(new PerformanceOptions
				{
					Priority = "High",
					StartHidden = true
				}));
				Store.Atomic(path, "{roto");
				PerformanceOptions performanceOptions = Configuration.Performance();
				Require(performanceOptions.Priority == "High" && performanceOptions.StartHidden);
			});
			Check("Config nula normaliza sin cierre", () =>
			{
				File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"Port\":null,\"Brightness\":999,\"FrameMs\":0}");
				Preferences preferences = Configuration.Preferences();
				Require(preferences.Port == "AUTO" && preferences.Brightness == 100 && preferences.FrameMs == 100);
			});
			Check("Diccionarios nulos normalizados", () =>
			{
				PerformanceOptions performanceOptions = new PerformanceOptions
				{
					Intervals = null,
					Individual = null,
					Shortcuts = null
				};
				Configuration.Normalize(performanceOptions);
				Require(performanceOptions.Intervals["Disk"] == 60000 && performanceOptions.Shortcuts["Cortar"] == "Ctrl+X");
			});
			Check("Opciones sensor publicadas sin carreras", () =>
			{
				RuntimeState.Options = new PerformanceOptions();
				RuntimeState.PublishOptions();
				Task task = Task.Run(() =>
				{
					for (int j = 0; j < 10000; j++)
					{
						Require(RuntimeState.SensorInterval("a", "Voltage") >= 250);
					}
				});
				for (int num = 0; num < 100; num++)
				{
					RuntimeState.Options.Intervals["Voltage"] = 1000 + num;
					RuntimeState.PublishOptions();
				}
				task.GetAwaiter().GetResult();
			});
			Check("Guardado concurrente completo y copia", () =>
			{
				string f = Path.Combine(folder, "atomic.json");
				Parallel.For(0, 12, (int num) =>
				{
					Store.Atomic(f, Store.Serialize(new
					{
						Text = new string((char)(97 + num), 12000)
					}));
				});
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(f));
				Require(jsonDocument.RootElement.GetProperty("Text").GetString().Length == 12000 && File.Exists(f + ".bak") && Directory.GetFiles(folder, "*.tmp").Length == 0);
			});
			Check("Error de guardado no trunca original", () =>
			{
				string path = Path.Combine(folder, "locked.json");
				Store.Atomic(path, "original");
				using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
				{
					bool result = false;
					try
					{
						Store.Atomic(path, "nuevo");
					}
					catch (IOException)
					{
						result = true;
					}
					Require(result);
				}
				Require(File.ReadAllText(path) == "original" && Directory.GetFiles(folder, "*.tmp").Length == 0);
			});
			Sensors sensors = new Sensors();
			try
			{
				Renderer renderer = new Renderer();
				string png = Path.Combine(folder, "valid.png");
				Renderer.Save(renderer.Render(new Project(), sensors), png);
				Check("Imagen dañada rechazada antes de copiar", () =>
				{
					string f = Path.Combine(folder, "corrupt.png");
					File.WriteAllText(f, "no es PNG");
					Reject(() =>
					{
						Store.AddAsset(f);
					});
				});
				Check("Formato ejecutable rechazado", () =>
				{
					string f = Path.Combine(folder, "design.exe");
					File.Copy(png, f);
					Reject(() =>
					{
						Store.AddAsset(f);
					});
				});
				Check("ZIP recursos completos sin colisiones", () =>
				{
					Project project = new Project
					{
						BackgroundAsset = Store.AddAsset(png)
					};
					string path = Path.Combine(folder, "ok.nova");
					Store.Export(project, path);
					Project project2 = Store.Import(path);
					Require(project2.BackgroundAsset != project.BackgroundAsset && File.ReadAllBytes(Store.Resolve(project2.BackgroundAsset)).SequenceEqual(File.ReadAllBytes(png)));
				});
				Check("ZIP traversal rechazado", () =>
				{
					string zip = Path.Combine(folder, "traversal.nova");
					using (ZipArchive zipArchive = ZipFile.Open(zip, ZipArchiveMode.Create))
					{
						using (StreamWriter streamWriter = new StreamWriter(zipArchive.CreateEntry("project.json").Open()))
						{
							streamWriter.Write(Store.Serialize(new Project()));
						}
						zipArchive.CreateEntry("../outside.png");
					}
					Reject(() =>
					{
						Store.Import(zip);
					});
					Require(!File.Exists(Path.Combine(folder, "outside.png")));
				});
				Check("ZIP duplicado rechazado", () =>
				{
					string zip = Path.Combine(folder, "duplicate.nova");
					using (ZipArchive zipArchive = ZipFile.Open(zip, ZipArchiveMode.Create))
					{
						zipArchive.CreateEntry("project.json");
						zipArchive.CreateEntry("PROJECT.JSON");
					}
					Reject(() =>
					{
						Store.Import(zip);
					});
				});
				Check("Importación fallida revierte recursos", () =>
				{
					Project o = new Project
					{
						BackgroundAsset = "valid.png",
						Layers = new List<Layer>
						{
							new Layer
							{
								Kind = "Image",
								Asset = "absent.png"
							}
						}
					};
					string zip = Path.Combine(folder, "incomplete.nova");
					using (ZipArchive zipArchive = ZipFile.Open(zip, ZipArchiveMode.Create))
					{
						using (StreamWriter streamWriter = new StreamWriter(zipArchive.CreateEntry("project.json").Open()))
						{
							streamWriter.Write(Store.Serialize(o));
						}
						zipArchive.CreateEntryFromFile(png, "assets/valid.png");
					}
					int num = Directory.GetFiles(Store.Assets).Length;
					Reject(() =>
					{
						Store.Import(zip);
					});
					Require(Directory.GetFiles(Store.Assets).Length == num);
				});
				Check("GIF excedido rechazado con presupuesto", () =>
				{
					Reject(() =>
					{
						GifFrames.CheckBudget(640, 480, 400);
					});
				});
				Check("GIF plantilla conserva animación", () =>
				{
					AnimatedBackground.Create();
					(BitmapSource[], int[]) tuple = GifFrames.Decode(Store.Resolve("nova-ambient.gif"));
					Require(tuple.Item1.Length == 4 && tuple.Item2.All((int d) => d == 1000) && !Renderer.Pixels(tuple.Item1[0]).SequenceEqual(Renderer.Pixels(tuple.Item1[3])));
				});
				Check("Render estático reutilizado exacto", () =>
				{
					Project p = Templates.Hardware("Render");
					Require(Renderer.Pixels(renderer.Render(p, sensors)).SequenceEqual(Renderer.Pixels(renderer.Render(p, sensors, reuse: true))));
				});
				Check("Render 400 capas con rotación y transparencia", () =>
				{
					Project project = new Project();
					for (int j = 0; j < 400; j++)
					{
						project.Layers.Add(new Layer
						{
							Kind = "Rectangle",
							X = j % 300,
							Y = j % 450,
							Width = 12.0,
							Height = 16.0,
							Rotation = j % 360,
							Opacity = 0.4
						});
					}
					Store.Validate(project);
					RenderTargetBitmap renderTargetBitmap = renderer.Render(project, sensors);
					Require(renderTargetBitmap.PixelWidth == 320 && renderTargetBitmap.PixelHeight == 480);
				});
				Check("Imagen ausente recuperable", () =>
				{
					Require(renderer.Render(new Project
					{
						BackgroundAsset = "absent.png"
					}, sensors).PixelWidth == 320);
				});
				Check("Antigüedad independiente del intervalo", () =>
				{
					Reading r = new Reading("id", "sensor", "CPU", "Temperature", "°C", 60.0)
					{
						SampledTick = 10000L
					};
					Require(!Sensors.IsStale(r, 14999L, 1000) && Sensors.IsStale(r, 15001L, 1000) && !Sensors.IsStale(r, 35000L, 15000));
				});
				Check("Categorías SSD y VRAM correctas", () =>
				{
					Require(RuntimeState.Category(new Reading("/gpu-nvidia/0/temperature/1", "GPU Memory", "RTX", "Temperature", "°C", null)) == "MemoryTemperature");
					Require(RuntimeState.Category(new Reading("/nvme/0/temperature/0", "Temperature", "SSD", "Temperature", "°C", null)) == "StorageTemperature");
				});
				Check("ETW frecuencia 60 FPS", () =>
				{
					using PresentCapture presentCapture = new PresentCapture();
					presentCapture.Target(2345);
					for (int j = 0; j <= 120; j++)
					{
						presentCapture.Accept(2345, 1uL, (double)j * 1000.0 / 60.0);
					}
					Require(Math.Abs(presentCapture.Read().fps.Value - 60.0) < 1E-05);
				});
				Check("ETW ignora PID ajeno y tiempos inválidos", () =>
				{
					using PresentCapture presentCapture = new PresentCapture();
					presentCapture.Target(2345);
					presentCapture.Accept(2346, 1uL, 0.0);
					presentCapture.Accept(2346, 1uL, 16.0);
					presentCapture.Accept(2345, 1uL, double.NaN);
					Require(!presentCapture.Read().fps.HasValue);
				});
				Check("ETW expira swapchain anterior", () =>
				{
					using PresentCapture presentCapture = new PresentCapture();
					presentCapture.Target(2345);
					for (int j = 0; j < 120; j++)
					{
						presentCapture.Accept(2345, 1uL, j * 16);
					}
					Thread.Sleep(3100);
					presentCapture.Accept(2345, 2uL, 4000.0);
					presentCapture.Accept(2345, 2uL, 4100.0);
					Require(Math.Abs(presentCapture.Read().fps.Value - 10.0) < 0.0001);
				});
				Check("Protocolo colores y bordes completo", () =>
				{
					byte[] array2 = Protocol.Command(197, 319, 479, 319, 479);
					int num = array2[0] * 4 + (array2[1] >> 6);
					int num2 = ((array2[1] & 0x3F) << 4) | (array2[2] >> 4);
					Require(num == 319 && num2 == 479 && array2[5] == 197);
					Require(Protocol.Rgb565(new byte[12]
					{
						0, 0, 255, 255, 0, 255, 0, 255, 255, 0,
						0, 255
					}, 3, 0, 0, 3, 1).SequenceEqual(new byte[6] { 0, 248, 224, 7, 31, 0 }));
				});
				SensorChecks();
				RuntimeState.Options = new PerformanceOptions
				{
					SendHz = 30
				};
				RuntimeState.PublishOptions();
				RuntimeState.Suspended = (RuntimeState.OutputOff = false);
				Check("USB falso frame completo, idéntico omitido y parcial", () =>
				{
					FakePort port = new FakePort();
					Device device = new Device(new Preferences
					{
						Simulation = false
					}, (string _) => port, () => "FAKE");
					try
					{
						byte[] array2 = new byte[614400];
						device.Submit(array2, 320, 480);
						Until(() => device.FramesSent == 1);
						long bytesSent = device.BytesSent;
						device.Submit(array2, 320, 480);
						Thread.Sleep(150);
						Require(device.BytesSent == bytesSent);
						byte[] array3 = (byte[])array2.Clone();
						array3[2] = byte.MaxValue;
						device.Submit(array3, 320, 480);
						Until(() => device.FramesSent == 2);
						Require(device.BytesSent - bytesSent == 8);
					}
					finally
					{
						if (device != null)
						{
							((IDisposable)device).Dispose();
						}
					}
				});
				Check("USB falso desconexión a mitad y recuperación", () =>
				{
					int calls = 0;
					List<FakePort> ports = new List<FakePort>();
					Device device = new Device(new Preferences
					{
						Simulation = false
					}, (string _) =>
					{
						FakePort fakePort = new FakePort
						{
							BeforeWrite = () =>
							{
								if (Interlocked.Increment(ref calls) == 5)
								{
									throw new IOException("USB desconectado (simulación)");
								}
							}
						};
						lock (ports)
						{
							ports.Add(fakePort);
							return fakePort;
						}
					}, () => "FAKE");
					try
					{
						device.Submit(new byte[614400], 320, 480);
						Until(() => device.Generation >= 2, 6000);
						device.Submit(new byte[614400], 320, 480);
						Until(() => device.FramesSent == 1);
						lock (ports)
						{
							Require(ports.Count >= 2 && ports[0].Disposed);
						}
					}
					finally
					{
						if (device != null)
						{
							((IDisposable)device).Dispose();
						}
					}
				});
				Check("USB falso cola acotada y cierre durante envío", () =>
				{
					FakePort port = new FakePort
					{
						DelayMs = 2
					};
					Device device = new Device(new Preferences
					{
						Simulation = false
					}, (string _) => port, () => "FAKE");
					long dropped = RuntimeState.Metrics.Dropped;
					for (int num = 0; num < 100; num++)
					{
						device.Submit(new byte[614400], 320, 480);
					}
					Require(RuntimeState.Metrics.Dropped > dropped);
					Stopwatch stopwatch = Stopwatch.StartNew();
					device.Dispose();
					device.Dispose();
					Require(stopwatch.ElapsedMilliseconds < 3000 && port.Disposed);
				});
				Check("Fotograma inválido rechazado antes de USB", () =>
				{
					Device device = new Device(new Preferences
					{
						Simulation = true
					});
					try
					{
						Reject(() =>
						{
							device.Submit(new byte[1], 320, 480);
						});
						Reject(() =>
						{
							device.Submit(new byte[10000], 10, 10);
						});
					}
					finally
					{
						if (device != null)
						{
							((IDisposable)device).Dispose();
						}
					}
				});
			}
			finally
			{
				if (sensors != null)
				{
					((IDisposable)sensors).Dispose();
				}
			}
		}
		finally
		{
			Store.Root = root;
		}
		string text = Store.Serialize(new
		{
			Time = DateTimeOffset.Now,
			Scope = "Pruebas automatizadas; USB simulado, sin escrituras al dispositivo",
			Results = results
		});
		File.WriteAllText(Path.Combine(root, "qa-results.json"), text);
		return text.Contains("\"Passed\": false") ? 1 : 0;
		static Point Corner(Layer l)
		{
			Matrix identity = Matrix.Identity;
			identity.RotateAt(l.Rotation, l.X + l.Width / 2.0, l.Y + l.Height / 2.0);
			return identity.Transform(new Point(l.X, l.Y));
		}
	}

	private static T Private<T>(Sensors sensors, string name)
	{
		return (T)typeof(Sensors).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sensors);
	}

	private static void Poll(Sensors sensors)
	{
		typeof(Sensors).GetMethod("Poll", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(sensors, null);
	}

	private static (IHardware hardware, ISensor sensor, HardwareFault hardwareFault, SensorValue sensorValue) Provider()
	{
		IHardware hardware = DispatchProxy.Create<IHardware, HardwareFault>();
		ISensor sensor = DispatchProxy.Create<ISensor, SensorValue>();
		return (hardware: hardware, sensor: sensor, hardwareFault: (HardwareFault)hardware, sensorValue: (SensorValue)sensor);
	}

	private static void SensorChecks()
	{
		Check("Tabla reutiliza filas y no notifica valores idénticos", () =>
		{
			Reading reading = new Reading("test", "CPU", "Intel", "Load", "%", 42.0)
			{
				SampledTick = Environment.TickCount64,
				State = "Disponible"
			};
			SensorRow sensorRow = new SensorRow(reading);
			int changes = 0;
			sensorRow.PropertyChanged += (object? _, PropertyChangedEventArgs _) =>
			{
				changes++;
			};
			sensorRow.Update(reading);
			int num = changes;
			sensorRow.Update(reading);
			Require(changes == num);
			sensorRow.Update(reading with
			{
				Value = 43.0
			});
			Require(changes == num + 2 && sensorRow.Identificador == "test" && sensorRow.ValorNumerico == 43.0);
		});
		Check("Guías alinean bordes con otros elementos", () =>
		{
			(double, double, double?, double?) tuple = AlignmentGuides.Match(new Rect(18.0, 40.0, 50.0, 30.0), new Rect[1]
			{
				new Rect(70.0, 100.0, 50.0, 30.0)
			}, 320, 480);
			Require(tuple.Item1 == 2.0 && tuple.Item3 == 70.0);
		});
		Check("Guías no atraen elementos fuera de tolerancia", () =>
		{
			(double, double, double?, double?) tuple = AlignmentGuides.Match(new Rect(20.0, 20.0, 15.0, 15.0), Array.Empty<Rect>(), 320, 480);
			Require(!tuple.Item3.HasValue && !tuple.Item4.HasValue);
		});
		Check("Disco lleno simulado conserva el archivo y limpia el temporal", () =>
		{
			string path = Path.Combine(Store.Root, "full-disk.json");
			Store.Atomic(path, "original");
			bool flag = false;
			try
			{
				SafeFiles.AtomicCore(path, "replacement", (Stream stream, byte[] bytes) =>
				{
					stream.Write(bytes, 0, 3);
					throw new IOException("ERROR_DISK_FULL (simulado)");
				});
			}
			catch (IOException)
			{
				flag = true;
			}
			Require(flag && File.ReadAllText(path) == "original" && Directory.GetFiles(Store.Root, "full-disk.json.*.tmp").Length == 0);
		});
		Check("Permiso denegado simulado conserva el archivo", () =>
		{
			string path = Path.Combine(Store.Root, "denied.json");
			Store.Atomic(path, "original");
			bool flag = false;
			try
			{
				SafeFiles.AtomicCore(path, "replacement", (Stream _, byte[] _) =>
				{
					throw new UnauthorizedAccessException("Permiso denegado (simulado)");
				});
			}
			catch (UnauthorizedAccessException)
			{
				flag = true;
			}
			Require(flag && File.ReadAllText(path) == "original");
		});
		Check("Transparencia se compone sobre negro como el panel físico", () =>
		{
			using Sensors sensors = new Sensors();
			byte[] array = Renderer.Pixels(new Renderer().Render(new Project
			{
				Background = "#00112233"
			}, sensors));
			Require(array[0] == 0 && array[1] == 0 && array[2] == 0 && array[3] == byte.MaxValue);
		});
		Check("Lectura limitada controla bytes reales, no metadatos ZIP", () =>
		{
			MemoryStream input = new MemoryStream(new byte[1024]);
			try
			{
				MemoryStream output = new MemoryStream();
				try
				{
					Reject(() =>
					{
						SafeFiles.CopyLimited(input, output, 100L);
					});
					Require(output.Length == 0);
				}
				finally
				{
					if (output != null)
					{
						((IDisposable)output).Dispose();
					}
				}
			}
			finally
			{
				if (input != null)
				{
					((IDisposable)input).Dispose();
				}
			}
		});
		Check("Reparación de configuración conserva la copia buena", () =>
		{
			string text = Path.Combine(Store.Root, "repaired.json");
			Store.Atomic(text, Store.Serialize(new Preferences
			{
				Brightness = 73
			}));
			Store.Atomic(text, "{roto");
			Preferences o = SafeFiles.Read<Preferences>(text, Configuration.Normalize);
			Store.Atomic(text, Store.Serialize(o));
			Require(JsonSerializer.Deserialize<Preferences>(File.ReadAllText(text + ".bak"), Store.Json).Brightness == 73);
		});
		Check("Proveedor real de Poll: fallo, N/D, historial y recuperación", () =>
		{
			using Sensors sensors = new Sensors();
			(IHardware, ISensor, HardwareFault, SensorValue) tuple = Provider();
			Private<Dictionary<string, (IHardware, ISensor)>>(sensors, "bindings")["test"] = (tuple.Item1, tuple.Item2);
			Private<Dictionary<string, Reading>>(sensors, "values")["test"] = new Reading("test", "Temperatura", "CPU", "Temperature", "°C", null);
			sensors.SetDemand(new string[2] { "test", "test" });
			sensors.SetCharts(new string[1] { "test" });
			Poll(sensors);
			long revision = sensors.Revision;
			Require(sensors.Get("test").Value == 42.0 && tuple.Item3.Updates == 1 && RuntimeState.Metrics.ActiveSensors == 1);
			sensors.RefreshIntervals();
			Poll(sensors);
			Require(sensors.Trail("test").Length == 2 && sensors.Revision > revision);
			tuple.Item3.Fail = true;
			sensors.RefreshIntervals();
			Poll(sensors);
			Require(!sensors.Get("test").Value.HasValue && sensors.Trail("test").Length == 0);
			tuple.Item3.Fail = false;
			tuple.Item4.Value = 47f;
			sensors.RefreshIntervals();
			Poll(sensors);
			Require(sensors.Get("test").Value == 47.0);
			sensors.SetDemand(Array.Empty<string>());
			int updates = tuple.Item3.Updates;
			Poll(sensors);
			Require(tuple.Item3.Updates == updates);
		});
		Check("Proveedor fallido aplica espera de 30s", () =>
		{
			using Sensors sensors = new Sensors();
			(IHardware, ISensor, HardwareFault, SensorValue) tuple = Provider();
			tuple.Item4.Value = null;
			Private<Dictionary<string, (IHardware, ISensor)>>(sensors, "bindings")["test"] = (tuple.Item1, tuple.Item2);
			Private<Dictionary<string, Reading>>(sensors, "values")["test"] = new Reading("test", "Temperatura", "CPU", "Temperature", "°C", null);
			sensors.SetDemand(new string[1] { "test" });
			for (int i = 0; i < 5; i++)
			{
				sensors.RefreshIntervals();
				Poll(sensors);
			}
			Require(Private<Dictionary<string, long>>(sensors, "due")["test"] - Environment.TickCount64 > 29000);
		});
		Check("Lectura obsoleta se invalida en la API pública", () =>
		{
			using Sensors sensors = new Sensors();
			Private<Dictionary<string, Reading>>(sensors, "values")["test"] = new Reading("test", "Temperatura", "CPU", "Temperature", "°C", 70.0)
			{
				SampledTick = Environment.TickCount64 - 10000,
				State = "Disponible"
			};
			Reading reading = sensors.Get("test");
			Require((object)reading != null && !reading.Value.HasValue && reading.State == "Obsoleto");
		});
		Check("Umbral usa lectura original aunque el dibujo esté suavizado", () =>
		{
			using Sensors sensors = new Sensors();
			RuntimeState.Options.SmoothMs = 5000;
			Private<Dictionary<string, Reading>>(sensors, "values")["test"] = new Reading("test", "Temperatura", "GPU", "Temperature", "°C", 80.0)
			{
				SampledTick = Environment.TickCount64
			};
			Private<Dictionary<string, (double, long)>>(sensors, "smooth")["test"] = (30.0, Environment.TickCount64);
			Layer item = new Layer
			{
				Kind = "Bar",
				Sensor = "test",
				X = 0.0,
				Y = 0.0,
				Width = 100.0,
				Height = 20.0,
				Color = "#ffffff",
				Fill = "#000000",
				Rules = new List<Rule>
				{
					new Rule
					{
						Above = 60.0,
						Color = "#ff8800"
					},
					new Rule
					{
						Above = 75.0,
						Color = "#ff0000"
					}
				}
			};
			byte[] array = Renderer.Pixels(new Renderer().Render(new Project
			{
				Layers = new List<Layer> { item }
			}, sensors));
			int num = 12840;
			Require(array[num] == 0 && array[num + 1] == 0 && array[num + 2] == byte.MaxValue);
			Require(sensors.Get("test").Value == 80.0);
			RuntimeState.Options.SmoothMs = 0;
		});
		Check("Formato numérico de precisión abusiva rechazado", () =>
		{
			Reject(() =>
			{
				Store.Validate(new Project
				{
					Layers = new List<Layer>
					{
						new Layer
						{
							Format = "F999999999"
						}
					}
				});
			});
		});
		Check("Fondo nulo rechazado", () =>
		{
			Reject(() =>
			{
				Store.Validate(new Project
				{
					BackgroundAsset = null
				});
			});
		});
	}
}
