using System.Collections.Generic;

namespace Glimbar.Rendering;

public record struct WebState(IReadOnlyList<WebTile> Tiles, string ActiveKey, bool Open, bool Alive);
