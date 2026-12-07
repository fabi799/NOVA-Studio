using System;
using System.Collections.Generic;

namespace Nova;

public static class LayerCommands
{
	public static List<Layer> Copies(IEnumerable<Layer> layers, double offset)
	{
		Dictionary<string, string> dictionary = new Dictionary<string, string>();
		List<Layer> list = new List<Layer>();
		foreach (Layer layer2 in layers)
		{
			Layer layer = Store.Clone(layer2);
			layer.Id = Guid.NewGuid().ToString("N");
			if (!string.IsNullOrEmpty(layer.Group))
			{
				if (!dictionary.TryGetValue(layer.Group, out var value))
				{
					value = (dictionary[layer.Group] = Guid.NewGuid().ToString("N"));
				}
				layer.Group = value;
			}
			layer.X += offset;
			layer.Y += offset;
			layer.Name += " copia";
			list.Add(layer);
		}
		return list;
	}

	public static void Reorder(Project p, HashSet<string> selected, int direction)
	{
		if (direction > 0)
		{
			for (int num = p.Layers.Count - 2; num >= 0; num--)
			{
				if (selected.Contains(p.Layers[num].Id) && !p.Layers[num].Locked && !selected.Contains(p.Layers[num + 1].Id))
				{
					List<Layer> layers = p.Layers;
					int index = num;
					List<Layer> layers2 = p.Layers;
					int index2 = num + 1;
					Layer value = p.Layers[num + 1];
					Layer value2 = p.Layers[num];
					layers[index] = value;
					layers2[index2] = value2;
				}
			}
			return;
		}
		for (int i = 1; i < p.Layers.Count; i++)
		{
			if (selected.Contains(p.Layers[i].Id) && !p.Layers[i].Locked && !selected.Contains(p.Layers[i - 1].Id))
			{
				List<Layer> layers = p.Layers;
				int index2 = i;
				List<Layer> layers3 = p.Layers;
				int index = i - 1;
				Layer value2 = p.Layers[i - 1];
				Layer value = p.Layers[i];
				layers[index2] = value2;
				layers3[index] = value;
			}
		}
	}

	public static void Resize(Layer layer, Layer original, double width, double height)
	{
		double num = original.Rotation * Math.PI / 180.0;
		double num2 = width - original.Width;
		double num3 = height - original.Height;
		layer.Width = width;
		layer.Height = height;
		layer.X = original.X + ((Math.Cos(num) - 1.0) * num2 - Math.Sin(num) * num3) / 2.0;
		layer.Y = original.Y + (Math.Sin(num) * num2 + (Math.Cos(num) - 1.0) * num3) / 2.0;
	}
}
