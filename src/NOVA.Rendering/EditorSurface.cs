using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova;

public sealed class EditorSurface : FrameworkElement
{
	public Project Project = new Project();

	public BitmapSource? Frame;

	public HashSet<string> Selected = new HashSet<string>();

	public bool Grid = true;

	public bool Snap = true;

	public int GridSize = 8;

	public Action? SelectionChanged;

	public Action? BeginEdit;

	public Action? Changed;

	private Point start;

	private Dictionary<string, Layer>? originals;

	private string mode = "";

	private double? guideX;

	private double? guideY;

	private bool gestureStarted;

	public EditorSurface()
	{
		Focusable = true;
		MouseLeftButtonDown += Down;
		MouseMove += Move;
		MouseLeftButtonUp += Up;
		LostMouseCapture += (object s, MouseEventArgs e) =>
		{
			originals = null;
			mode = "";
			InvalidateVisual();
		};
		KeyDown += (object s, KeyEventArgs e) =>
		{
			if (e.Key == Key.Escape && originals != null)
			{
				foreach (Layer item in Project.Layers.Where((Layer l) => originals.ContainsKey(l.Id)))
				{
					Layer layer = originals[item.Id];
					item.X = layer.X;
					item.Y = layer.Y;
					item.Width = layer.Width;
					item.Height = layer.Height;
					item.Rotation = layer.Rotation;
				}
				originals = null;
				ReleaseMouseCapture();
				Changed?.Invoke();
				e.Handled = true;
			}
		};
	}

	private static readonly Pen SelectPen = CreateFrozenPen("#4C8DFF", 1.0, null);
	private static readonly Pen GuidePen = CreateFrozenPen("#E5A93C", 0.75, DashStyles.Dash);
	private static readonly Pen OutOfBoundsPen = CreateFrozenPen("#E5A93C", 1.0, DashStyles.Dot);
	private static readonly Pen GridPen = CreateFrozenGridPen();

	private DrawingGroup? cachedGrid;
	private int cachedGridW;
	private int cachedGridH;
	private int cachedGridStep;

	private static Pen CreateFrozenPen(string hex, double thickness, DashStyle? dash)
	{
		Pen p = new(Renderer.Brush(hex), thickness);
		if (dash != null)
		{
			p.DashStyle = dash;
		}
		p.Freeze();
		return p;
	}

	private static Pen CreateFrozenGridPen()
	{
		SolidColorBrush b = new(Color.FromArgb(25, 160, 180, 200));
		b.Freeze();
		Pen p = new(b, 0.5);
		p.Freeze();
		return p;
	}

	public int CountOutOfBounds()
	{
		Rect canvas = new(0.0, 0.0, Project.Width, Project.Height);
		int count = 0;
		foreach (Layer l in Project.Layers)
		{
			if (!l.Visible)
			{
				continue;
			}
			Rect bounds = AlignmentGuides.Bounds(l);
			if (bounds.Left < canvas.Left || bounds.Top < canvas.Top || bounds.Right > canvas.Right || bounds.Bottom > canvas.Bottom)
			{
				count++;
			}
		}
		return count;
	}

	protected override void OnRender(DrawingContext dc)
	{
		dc.DrawRectangle(Brushes.Black, null, new Rect(0.0, 0.0, Project.Width, Project.Height));
		if (Frame != null)
		{
			dc.DrawImage(Frame, new Rect(0.0, 0.0, Project.Width, Project.Height));
		}
		if (Grid)
		{
			if (cachedGrid == null || cachedGridW != Project.Width || cachedGridH != Project.Height || cachedGridStep != GridSize)
			{
				DrawingGroup g = new();
				using (DrawingContext gdc = g.Open())
				{
					for (int i = GridSize; i < Project.Width; i += GridSize)
					{
						gdc.DrawLine(GridPen, new Point(i, 0.0), new Point(i, Project.Height));
					}
					for (int j = GridSize; j < Project.Height; j += GridSize)
					{
						gdc.DrawLine(GridPen, new Point(0.0, j), new Point(Project.Width, j));
					}
				}
				g.Freeze();
				cachedGrid = g;
				cachedGridW = Project.Width;
				cachedGridH = Project.Height;
				cachedGridStep = GridSize;
			}
			dc.DrawDrawing(cachedGrid);
		}
		Rect canvasRect = new(0.0, 0.0, Project.Width, Project.Height);
		foreach (Layer layer in Project.Layers)
		{
			if (!layer.Visible)
			{
				continue;
			}
			Rect bounds = AlignmentGuides.Bounds(layer);
			if (bounds.Left < canvasRect.Left || bounds.Top < canvasRect.Top || bounds.Right > canvasRect.Right || bounds.Bottom > canvasRect.Bottom)
			{
				dc.DrawRectangle(null, OutOfBoundsPen, bounds);
			}
		}
		foreach (Layer item in Project.Layers.Where((Layer l) => Selected.Contains(l.Id)))
		{
			dc.PushTransform(new RotateTransform(item.Rotation, item.X + item.Width / 2.0, item.Y + item.Height / 2.0));
			dc.DrawRectangle(null, SelectPen, new Rect(item.X, item.Y, item.Width, item.Height));
			dc.DrawRectangle(Brushes.White, SelectPen, new Rect(item.X + item.Width - 3.0, item.Y + item.Height - 3.0, 6.0, 6.0));
			dc.DrawEllipse(Brushes.White, SelectPen, new Point(item.X + item.Width / 2.0, item.Y - 13.0), 3.0, 3.0);
			dc.DrawLine(SelectPen, new Point(item.X + item.Width / 2.0, item.Y), new Point(item.X + item.Width / 2.0, item.Y - 10.0));
			dc.Pop();
		}
		if (originals != null)
		{
			if (guideX.HasValue)
			{
				dc.DrawLine(GuidePen, new Point(guideX.Value, 0.0), new Point(guideX.Value, Project.Height));
			}
			if (guideY.HasValue)
			{
				dc.DrawLine(GuidePen, new Point(0.0, guideY.Value), new Point(Project.Width, guideY.Value));
			}
		}
	}

	private static Point Local(Layer l, Point p)
	{
		Matrix identity = Matrix.Identity;
		identity.RotateAt(0.0 - l.Rotation, l.X + l.Width / 2.0, l.Y + l.Height / 2.0);
		return identity.Transform(p);
	}

	private void Down(object s, MouseButtonEventArgs e)
	{
		Focus();
		start = e.GetPosition(this);
		Layer hit = Project.Layers.AsEnumerable().Reverse().FirstOrDefault((Layer l) => l.Visible && !l.Locked && (new Rect(l.X, l.Y, l.Width, l.Height).Contains(Local(l, start)) || (Selected.Contains(l.Id) && new Rect(l.X - 5.0, l.Y - 19.0, l.Width + 10.0, l.Height + 24.0).Contains(Local(l, start)))));
		if (hit == null)
		{
			Selected.Clear();
			SelectionChanged?.Invoke();
			InvalidateVisual();
			return;
		}
		if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Selected.Contains(hit.Id))
		{
			foreach (Layer item in Project.Layers.Where((Layer l) => l.Id == hit.Id || (!string.IsNullOrEmpty(hit.Group) && l.Group == hit.Group)))
			{
				Selected.Remove(item.Id);
			}
			SelectionChanged?.Invoke();
			InvalidateVisual();
			return;
		}
		if (!Selected.Contains(hit.Id))
		{
			if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
			{
				Selected.Clear();
			}
			foreach (Layer item2 in from l in Project.Layers
				where l.Id == hit.Id || (!string.IsNullOrEmpty(hit.Group) && l.Group == hit.Group)
				where l.Visible && !l.Locked
				select l)
			{
				Selected.Add(item2.Id);
			}
		}
		Point point = Local(hit, start);
		ref string reference = ref mode;
		string text;
		if (Math.Abs(point.X - hit.X - hit.Width) < 7.0 && Math.Abs(point.Y - hit.Y - hit.Height) < 7.0)
		{
			text = "resize";
		}
		else
		{
			text = ((Math.Abs(point.X - hit.X - hit.Width / 2.0) < 8.0 && Math.Abs(point.Y - hit.Y + 13.0) < 8.0) ? "rotate" : "move");
		}
		reference = text;
		gestureStarted = false;
		guideX = (guideY = null);
		originals = Project.Layers.Where((Layer l) => Selected.Contains(l.Id) && !l.Locked).ToDictionary((Layer l) => l.Id, Store.Clone);
		CaptureMouse();
		SelectionChanged?.Invoke();
		InvalidateVisual();
		e.Handled = true;
	}

	private double SnapValue(double v)
	{
		if (!Snap)
		{
			return Math.Round(v);
		}
		return Math.Round(v / (double)GridSize) * (double)GridSize;
	}

	private void Move(object s, MouseEventArgs e)
	{
		if (originals == null)
		{
			return;
		}
		Point position = e.GetPosition(this);
		double num = position.X - start.X;
		double num2 = position.Y - start.Y;
		if (!gestureStarted)
		{
			if (Math.Abs(num) < 0.25 && Math.Abs(num2) < 0.25)
			{
				return;
			}
			BeginEdit?.Invoke();
			gestureStarted = true;
		}
		if (mode == "move" && originals.Count > 0)
		{
			Layer layer = originals.Values.First();
			num = SnapValue(layer.X + num) - layer.X;
			num2 = SnapValue(layer.Y + num2) - layer.Y;
			Rect empty = Rect.Empty;
			foreach (Layer value in originals.Values)
			{
				empty.Union(AlignmentGuides.Bounds(value));
			}
			empty.Offset(num, num2);
			(double, double, double?, double?) tuple = AlignmentGuides.Match(empty, Project.Layers.Where((Layer l) => l.Visible && !originals.ContainsKey(l.Id)).Select(AlignmentGuides.Bounds), Project.Width, Project.Height);
			guideX = tuple.Item3;
			guideY = tuple.Item4;
			if (Snap)
			{
				num += tuple.Item1;
				num2 += tuple.Item2;
			}
		}
		foreach (Layer item in Project.Layers.Where((Layer l) => originals.ContainsKey(l.Id)))
		{
			Layer layer2 = originals[item.Id];
			if (mode == "move")
			{
				item.X = layer2.X + num;
				item.Y = layer2.Y + num2;
				continue;
			}
			if (mode == "resize")
			{
				double num3 = (0.0 - layer2.Rotation) * Math.PI / 180.0;
				double num4 = num * Math.Cos(num3) - num2 * Math.Sin(num3);
				double num5 = num * Math.Sin(num3) + num2 * Math.Cos(num3);
				LayerCommands.Resize(item, layer2, Math.Clamp(SnapValue(layer2.Width + num4), 4.0, 4096.0), Math.Clamp(SnapValue(layer2.Height + num5), 4.0, 4096.0));
				continue;
			}
			Rect empty2 = Rect.Empty;
			foreach (Layer value2 in originals.Values)
			{
				empty2.Union(AlignmentGuides.Bounds(value2));
			}
			double num6 = empty2.X + empty2.Width / 2.0;
			double num7 = empty2.Y + empty2.Height / 2.0;
			double num8 = (Math.Atan2(position.Y - num7, position.X - num6) - Math.Atan2(start.Y - num7, start.X - num6)) * 180.0 / Math.PI;
			Point point = new RotateTransform(num8, num6, num7).Transform(new Point(layer2.X + layer2.Width / 2.0, layer2.Y + layer2.Height / 2.0));
			item.X = point.X - layer2.Width / 2.0;
			item.Y = point.Y - layer2.Height / 2.0;
			item.Rotation = Math.Round(layer2.Rotation + num8);
		}
		Changed?.Invoke();
	}

	private void Up(object s, MouseButtonEventArgs e)
	{
		if (originals != null)
		{
			originals = null;
			ReleaseMouseCapture();
			Changed?.Invoke();
			SelectionChanged?.Invoke();
		}
	}
}
