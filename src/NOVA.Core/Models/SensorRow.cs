using System;
using System.ComponentModel;

namespace Nova;

public sealed class SensorRow : INotifyPropertyChanged
{
	public string Dispositivo { get; }

	public string Sensor { get; }

	public string Tipo { get; }

	public string Unidad { get; }

	public string Identificador { get; }

	public string SearchKey { get; }

	public string Valor { get; private set; } = "N/D";

	public double? ValorNumerico { get; private set; }

	public string Estado { get; private set; } = "";

	public string Antiguedad { get; private set; } = "";

	public event PropertyChangedEventHandler? PropertyChanged;

	public SensorRow(Reading r)
	{
		Dispositivo = r.Device;
		Sensor = r.Name;
		Tipo = r.Type;
		Unidad = r.Unit;
		Identificador = r.Id;
		SearchKey = r.Name + " " + r.Device + " " + r.Id;
	}

	public void Update(Reading r)
	{
		string text = r.Value?.ToString("0.###") ?? "N/D";
		string text2 = ((r.SampledTick > 0) ? (Math.Max(0L, Environment.TickCount64 - r.SampledTick) / 1000 + " s") : "—");
		if (Valor != text)
		{
			Valor = text;
			Changed("Valor");
		}
		if (ValorNumerico != r.Value)
		{
			ValorNumerico = r.Value;
			Changed("ValorNumerico");
		}
		if (Estado != r.State)
		{
			Estado = r.State;
			Changed("Estado");
		}
		if (Antiguedad != text2)
		{
			Antiguedad = text2;
			Changed("Antiguedad");
		}
	}

	private void Changed(string name)
	{
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
	}
}
