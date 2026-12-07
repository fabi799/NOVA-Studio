namespace Nova;

public sealed class Metrics
{
	public long SensorBatches;

	public long SensorPublications;

	public long SensorErrors;

	public long SensorStaleFallbacks;

	public long Rendered;

	public long RenderSkipped;

	public long Encoded;

	public long Sent;

	public long SameFrames;

	public long Dropped;

	public long UsbErrors;

	public long UsbBytes;

	public double SensorMs;

	public double RenderMs;

	public double EncodeMs;

	public double SendMs;

	public int ActiveSensors;

	public int ActiveHardware;

	public string SensorState = "Iniciando";

	public string DeviceState = "Iniciando";

	public string FpsState = "Inactivo";

	public object View()
	{
		return new
		{
			SensorBatches, SensorPublications, SensorErrors, SensorStaleFallbacks, Rendered, RenderSkipped, Encoded, Sent, SameFrames, Dropped, UsbErrors, UsbBytes,
			SensorMs, RenderMs, EncodeMs, SendMs, ActiveSensors, ActiveHardware, SensorState, DeviceState, FpsState
		};
	}
}
