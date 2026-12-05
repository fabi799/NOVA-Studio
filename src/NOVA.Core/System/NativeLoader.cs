using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Nova;

public static class NativeLoader
{
	public static void Secure()
	{
		if (!SetDefaultDllDirectories(4096u))
		{
			throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo restringir la búsqueda de bibliotecas nativas.");
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetDefaultDllDirectories(uint flags);
}
