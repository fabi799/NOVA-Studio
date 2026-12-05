using System;
using System.IO;
using System.Text;

namespace Nova;

public static class AnimatedBackground
{
	public const string Name = "nova-ambient.gif";

	public static void Create()
	{
		string path = Store.Resolve("nova-ambient.gif");
		if (File.Exists(path))
		{
			return;
		}
		using FileStream output = File.Create(path);
		using BinaryWriter binaryWriter = new BinaryWriter(output);
		binaryWriter.Write(Encoding.ASCII.GetBytes("GIF89a"));
		binaryWriter.Write((ushort)32);
		binaryWriter.Write((ushort)48);
		binaryWriter.Write((byte)129);
		binaryWriter.Write((byte)0);
		binaryWriter.Write((byte)0);
		binaryWriter.Write(new byte[12]
		{
			17, 24, 32, 20, 29, 39, 23, 33, 44, 26,
			37, 49
		});
		binaryWriter.Write(new byte[3] { 33, 255, 11 });
		binaryWriter.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
		binaryWriter.Write(new byte[5] { 3, 1, 0, 0, 0 });
		for (int i = 0; i < 4; i++)
		{
			binaryWriter.Write(new byte[9] { 33, 249, 4, 4, 100, 0, 0, 0, 44 });
			binaryWriter.Write((ushort)0);
			binaryWriter.Write((ushort)0);
			binaryWriter.Write((ushort)32);
			binaryWriter.Write((ushort)48);
			binaryWriter.Write((byte)0);
			binaryWriter.Write((byte)2);
			MemoryStream data = new MemoryStream();
			int bits;
			int buffer;
			try
			{
				bits = 0;
				buffer = 0;
				for (int j = 0; j < 48; j++)
				{
					for (int k = 0; k < 32; k++)
					{
						Code(4);
						Code(Math.Clamp((j + i * 3) / 16, 0, 3));
					}
				}
				Code(5);
				if (bits > 0)
				{
					data.WriteByte((byte)buffer);
				}
				byte[] array = data.ToArray();
				for (int l = 0; l < array.Length; l += 255)
				{
					int num = Math.Min(255, array.Length - l);
					binaryWriter.Write((byte)num);
					binaryWriter.Write(array, l, num);
				}
				binaryWriter.Write((byte)0);
			}
			finally
			{
				if (data != null)
				{
					((IDisposable)data).Dispose();
				}
			}
			void Code(int n)
			{
				buffer |= n << bits;
				bits += 3;
				for (; bits >= 8; bits -= 8)
				{
					data.WriteByte((byte)buffer);
					buffer >>= 8;
				}
			}
		}
		binaryWriter.Write((byte)59);
	}
}
