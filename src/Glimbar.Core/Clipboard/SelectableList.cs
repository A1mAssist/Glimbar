using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Clipboard;

public sealed record SelectableList<T> where T : class
{
	public const int MaxItems = 9;
	public static readonly SelectableList<T> Empty = new([], 0);

	public SelectableList(IReadOnlyList<T> items, int index) => (Items, Index) = (items, index);

	public IReadOnlyList<T> Items { get; init; }
	public int Index { get; init; }
	public int Count => Items.Count;
	public bool IsStacked => Count > 1;
	public T? Current => Count == 0 ? null : Items[Math.Clamp(Index, 0, Count - 1)];
	public string Position => Count == 0 ? "" : $"{Math.Clamp(Index, 0, Count - 1) + 1}/{Count}";

	public static SelectableList<T> FromSingleItem(T item) => new([item], 0);

	public SelectableList<T> Prepend(T item, bool keepSelection = false)
	{
		if (keepSelection && Index == MaxItems - 1)
			return new([item, .. Items.Take(MaxItems - 2), Items[Index]], Index);
		return new([item, .. Items.Take(MaxItems - 1)], keepSelection && Count > 0 ? Index + 1 : 0);
	}

	private int Destination(int delta) => (int)Math.Clamp((long)Index + delta, 0, Math.Max(0, Count - 1));

	public bool CanMoveSelection(int delta) => Count > 0 && delta != 0 && Destination(Math.Sign(delta)) != Index;

	public SelectableList<T> MoveSelection(int delta)
	{
		int next = Destination(delta);
		return Count == 0 || next == Index ? this : this with { Index = next };
	}

	public SelectableList<T> ReplaceItem(T oldItem, T newItem)
	{
		for (int i = 0; i < Count; i++)
		{
			if (!ReferenceEquals(Items[i], oldItem)) continue;
			var copy = Items.ToArray();
			copy[i] = newItem;
			return this with { Items = Array.AsReadOnly(copy) };
		}
		return this;
	}

	public void Deconstruct(out IReadOnlyList<T> items, out int selectedIndex) => (items, selectedIndex) = (Items, Index);
}
