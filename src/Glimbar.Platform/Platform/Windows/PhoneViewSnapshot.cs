using System.Collections.Generic;
using Glimbar.Rendering;

namespace Glimbar.Platform.Windows;

internal sealed record PhoneViewSnapshot(PhoneShareState State, IReadOnlyList<ShelfItem> Shelf)
{
	public static readonly PhoneViewSnapshot Empty = new(PhoneShareState.Empty, []);
}
