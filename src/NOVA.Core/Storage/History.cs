using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Nova;

public sealed class History
{
	private static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };

	private readonly LinkedList<string> undo = new();

	private readonly Stack<string> redo = new();

	public bool CanUndo => undo.Count > 0;

	public bool CanRedo => redo.Count > 0;

	public void Push(Project p)
	{
		undo.AddLast(JsonSerializer.Serialize(p, CompactJson));
		redo.Clear();
		while (undo.Count > 100)
		{
			undo.RemoveFirst();
		}
	}

	public Project Undo(Project p)
	{
		if (undo.Count == 0)
		{
			return p;
		}
		redo.Push(JsonSerializer.Serialize(p, CompactJson));
		string state = undo.Last!.Value;
		undo.RemoveLast();
		return JsonSerializer.Deserialize<Project>(state, CompactJson)!;
	}

	public Project Redo(Project p)
	{
		if (redo.Count == 0)
		{
			return p;
		}
		undo.AddLast(JsonSerializer.Serialize(p, CompactJson));
		while (undo.Count > 100)
		{
			undo.RemoveFirst();
		}
		return JsonSerializer.Deserialize<Project>(redo.Pop(), CompactJson)!;
	}

	public void Clear()
	{
		undo.Clear();
		redo.Clear();
	}
}
