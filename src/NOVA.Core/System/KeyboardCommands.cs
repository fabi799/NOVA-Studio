using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Input;

namespace Nova;

public static class KeyboardCommands
{
	public static readonly Dictionary<string, string> Defaults = new Dictionary<string, string>
	{
		["Guardar"] = "Ctrl+S",
		["Deshacer"] = "Ctrl+Z",
		["Rehacer"] = "Ctrl+Y",
		["Copiar"] = "Ctrl+C",
		["Cortar"] = "Ctrl+X",
		["Pegar"] = "Ctrl+V",
		["Duplicar"] = "Ctrl+D",
		["Agrupar"] = "Ctrl+G",
		["Desagrupar"] = "Ctrl+Shift+G",
		["Seleccionar todo"] = "Ctrl+A",
		["Eliminar"] = "Delete"
	};

	public static KeyGesture Parse(string text)
	{
		try
		{
			return (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(text);
		}
		catch (Exception ex) when ((ex is ArgumentException || ex is NotSupportedException || ex is FormatException) ? true : false)
		{
			throw new InvalidDataException("Atajo no válido: " + text, ex);
		}
	}

	public static void Validate(Dictionary<string, string> shortcuts)
	{
		HashSet<(Key, ModifierKeys)> hashSet = new HashSet<(Key, ModifierKeys)>();
		foreach (KeyValuePair<string, string> shortcut in shortcuts)
		{
			if (!Defaults.ContainsKey(shortcut.Key))
			{
				throw new InvalidDataException("Comando desconocido: " + shortcut.Key);
			}
			KeyGesture keyGesture = Parse(shortcut.Value);
			if (!hashSet.Add((keyGesture.Key, keyGesture.Modifiers)))
			{
				throw new InvalidDataException("Atajo duplicado: " + shortcut.Value);
			}
		}
	}
}
