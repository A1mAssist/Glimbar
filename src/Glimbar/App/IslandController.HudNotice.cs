using System;
using Glimbar.Platform.Windows;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record HudNotice(NotificationItem Item, Action? OnClick, bool Stacks = false);
}
