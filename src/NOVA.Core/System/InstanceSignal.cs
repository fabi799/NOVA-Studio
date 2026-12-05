using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Nova;

public static class InstanceSignal
{
	private static readonly Lazy<uint> message = new Lazy<uint>(() => RegisterWindowMessage("NOVA-Studio-Reveal" + RuntimeState.InstanceSuffix));

	public static uint Message => message.Value;

	public static void Allow(nint handle)
	{
		if (Startup.Elevated && !ChangeWindowMessageFilterEx(handle, Message, 1u, IntPtr.Zero))
		{
			Store.Log(new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo permitir la notificación de apertura."));
		}
	}

	public static void Reveal()
	{
		if (!PostMessage(new IntPtr(65535), Message, IntPtr.Zero, IntPtr.Zero))
		{
			Store.Log(new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo notificar a la instancia existente."));
		}
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern uint RegisterWindowMessage(string name);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool ChangeWindowMessageFilterEx(nint handle, uint message, uint action, nint changeInfo);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool PostMessage(nint window, uint message, nint w, nint l);
}
