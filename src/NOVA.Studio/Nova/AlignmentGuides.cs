using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Nova;

public static class AlignmentGuides
{
	public static Rect Bounds(Layer layer)
	{
		return new RotateTransform(layer.Rotation, layer.X + layer.Width / 2.0, layer.Y + layer.Height / 2.0).TransformBounds(new Rect(layer.X, layer.Y, layer.Width, layer.Height));
	}

	public static (double dx, double dy, double? x, double? y) Match(Rect moving, IEnumerable<Rect> neighbors, int width, int height)
	{
		Rect[] source = neighbors.ToArray();
		IEnumerable<double> to = source.SelectMany((Rect r) => new double[3]
		{
			r.Left,
			r.Left + r.Width / 2.0,
			r.Right
		}).Concat(new double[3]
		{
			0.0,
			(double)width / 2.0,
			width
		});
		IEnumerable<double> to2 = source.SelectMany((Rect r) => new double[3]
		{
			r.Top,
			r.Top + r.Height / 2.0,
			r.Bottom
		}).Concat(new double[3]
		{
			0.0,
			(double)height / 2.0,
			height
		});
		(double, double?) tuple = Axis(new double[3]
		{
			moving.Left,
			moving.Left + moving.Width / 2.0,
			moving.Right
		}, to);
		(double, double?) tuple2 = Axis(new double[3]
		{
			moving.Top,
			moving.Top + moving.Height / 2.0,
			moving.Bottom
		}, to2);
		return (dx: tuple.Item1, dy: tuple2.Item1, x: tuple.Item2, y: tuple2.Item2);
		static (double offset, double? guide) Axis(IEnumerable<double> from, IEnumerable<double> enumerable)
		{
			double num = 4.0;
			double item = 0.0;
			double? item2 = null;
			foreach (double item3 in enumerable)
			{
				foreach (double item4 in from)
				{
					if (Math.Abs(item3 - item4) < num)
					{
						num = Math.Abs(item3 - item4);
						item = item3 - item4;
						item2 = item3;
					}
				}
			}
			return (offset: item, guide: item2);
		}
	}
}
