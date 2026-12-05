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
		EncodeRgb565(bgra, width, x, y, w, h, array);
		return array;
	}

	/// <summary>
	/// Fast pointer-based BGRA32 -> RGB565 little-endian encoder with zero per-pixel bounds checks.
	/// Returns number of bytes written (w * h * 2).
	/// </summary>
	public static unsafe int EncodeRgb565(ReadOnlySpan<byte> bgra, int strideWidth, int x, int y, int w, int h, Span<byte> destination)
	{
		int totalBytes = w * h * 2;
		if (w <= 0 || h <= 0)
		{
			return 0;
		}
		fixed (byte* srcBase = bgra)
		fixed (byte* dstBase = destination)
		{
			ushort* dst = (ushort*)dstBase;
			for (int row = y; row < y + h; row++)
			{
				uint* rowPtr = (uint*)srcBase + row * strideWidth + x;
				int col = 0;
				int end4 = w - 3;
				for (; col < end4; col += 4)
				{
					uint p0 = rowPtr[col];
					uint p1 = rowPtr[col + 1];
					uint p2 = rowPtr[col + 2];
					uint p3 = rowPtr[col + 3];
					dst[0] = (ushort)(((p0 >> 8) & 0xF800) | ((p0 >> 5) & 0x07E0) | ((p0 >> 3) & 0x001F));
					dst[1] = (ushort)(((p1 >> 8) & 0xF800) | ((p1 >> 5) & 0x07E0) | ((p1 >> 3) & 0x001F));
					dst[2] = (ushort)(((p2 >> 8) & 0xF800) | ((p2 >> 5) & 0x07E0) | ((p2 >> 3) & 0x001F));
					dst[3] = (ushort)(((p3 >> 8) & 0xF800) | ((p3 >> 5) & 0x07E0) | ((p3 >> 3) & 0x001F));
					dst += 4;
				}
				for (; col < w; col++)
				{
					uint p = rowPtr[col];
					*dst++ = (ushort)(((p >> 8) & 0xF800) | ((p >> 5) & 0x07E0) | ((p >> 3) & 0x001F));
				}
			}
		}
		return totalBytes;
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
