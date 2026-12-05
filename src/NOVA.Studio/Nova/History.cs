using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Nova;

public sealed class History
{
	private readonly Stack<string> undo = new Stack<string>();

	private readonly Stack<string> redo = new Stack<string>();

	public void Push(Project p)
	{
		undo.Push(Store.Serialize(p));
		redo.Clear();
		if (undo.Count > 100)
		{
			string[] array = undo.Take(100).Reverse().ToArray();
			undo.Clear();
			string[] array2 = array;
			foreach (string item in array2)
			{
				undo.Push(item);
			}
		}
	}

	public Project Undo(Project p)
	{
		if (undo.Count == 0)
		{
			return p;
		}
		redo.Push(Store.Serialize(p));
		return JsonSerializer.Deserialize<Project>(undo.Pop(), Store.Json);
	}

	public Project Redo(Project p)
	{
		if (redo.Count == 0)
		{
			return p;
		}
		undo.Push(Store.Serialize(p));
		return JsonSerializer.Deserialize<Project>(redo.Pop(), Store.Json);
	}

	public void Clear()
	{
		undo.Clear();
		redo.Clear();
	}
}
