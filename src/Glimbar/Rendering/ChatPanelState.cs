using System.Collections.Generic;

namespace Glimbar.Rendering;

public record struct ChatPanelState(bool Running, bool DrawerOpen, IReadOnlyList<string> Status);
