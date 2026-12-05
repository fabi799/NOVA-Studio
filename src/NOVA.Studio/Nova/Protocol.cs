using System;
using System.IO.Ports;
using Microsoft.Win32;

namespace Nova;

public static class Protocol
{
	public static byte[] Command(byte command, int x = 0, int y = 0, int ex = 0, int ey = 0)
	{
		return new byte[6]
		{
			(byte)(x >> 2),
			(byte)(((x & 3) << 6) | (y >> 4)),
			(byte)(((y & 0xF) << 4) | (ex >> 6)),
			(byte)(((ex & 0x3F) << 2) | (ey >> 8)),
			(byte)ey,
			command
		};
	}

	public static byte[] Orientation(int width, int height, int rotation)
	{
		return new byte[16]
		{
			0,
			0,
			0,
			0,
			0,
			121,
			(byte)(100 + rotation),
			(byte)(width >> 8),
			(byte)width,
			(byte)(height >> 8),
			(byte)height,
			0,
			0,
			0,
			0,
			0
		};
	}

	public static byte[] Rgb565(byte[] bgra, int width, int x, int y, int w, int h)
	{
		byte[] array = new byte[w * h * 2];
		int num = 0;
		for (int i = y; i < y + h; i++)
		{
			for (int j = x; j < x + w; j++)
			{
				int num2 = (i * width + j) * 4;
				ushort num3 = (ushort)((bgra[num2 + 2] >> 3 << 11) | (bgra[num2 + 1] >> 2 << 5) | (bgra[num2] >> 3));
				array[num++] = (byte)num3;
				array[num++] = (byte)(num3 >> 8);
			}
		}
		return array;
	}

	public static string? Detect()
	{
		using RegistryKey registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\USB\\VID_1A86&PID_5722");
		if (registryKey == null)
		{
			return null;
		}
		string[] portNames = SerialPort.GetPortNames();
		string[] subKeyNames = registryKey.GetSubKeyNames();
		foreach (string text in subKeyNames)
		{
			using RegistryKey registryKey2 = registryKey.OpenSubKey(text + "\\Device Parameters");
			if (registryKey2?.GetValue("PortName") is string text2 && portNames.Contains(text2, StringComparer.OrdinalIgnoreCase))
			{
				return text2;
			}
		}
		return null;
	}
}
