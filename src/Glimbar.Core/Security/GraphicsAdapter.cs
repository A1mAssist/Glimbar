namespace Glimbar.Core.Security;

public record struct GraphicsAdapter(bool IsSoftware, bool RunsIsland, bool DrivesScreen = false, bool UserChose = false);
