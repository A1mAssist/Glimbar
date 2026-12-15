using System;
using System.Collections.Generic;
using Glimbar.Scene;

namespace Glimbar.Rendering;

public record struct ControlListState(ControlListKind Kind, string Title, IReadOnlyList<ControlListRow> Rows, string Message, string Link, float Scroll)
{
	public static readonly ControlListState Empty = new ControlListState(ControlListKind.None, "", Array.Empty<ControlListRow>(), "", "", 0f);
}
