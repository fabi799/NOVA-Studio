using System;
using System.IO.Ports;

namespace Nova;

public sealed class SerialScreenPort : IScreenPort, IDisposable
{
	private readonly SerialPort port;

	public bool IsOpen => port.IsOpen;

	public SerialScreenPort(string name)
	{
		port = new SerialPort(name, 115200, Parity.None, 8, StopBits.One)
		{
			DtrEnable = true,
			RtsEnable = true,
			ReadTimeout = 1000,
			WriteTimeout = 1500
		};
	}

	public void Open()
	{
		port.Open();
	}

	public void Write(byte[] buffer, int offset, int count)
	{
		port.Write(buffer, offset, count);
	}

	public void Dispose()
	{
		port.Dispose();
	}
}
