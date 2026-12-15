using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public static class OverlayModuleCatalog
{
	private static readonly (string File, string Program)[] _overlayModules = new (string, string)[8]
	{
		("RTSSHooks64.dll", "RivaTuner Statistics Server / MSI Afterburner"),
		("GameOverlayRenderer64.dll", "Steam overlay"),
		("DiscordHook64.dll", "Discord overlay"),
		("NvPresent64.dll", "NVIDIA app overlay and filters"),
		("graphics-hook64.dll", "OBS Studio game capture"),
		("EOSOVH-Win64-Shipping.dll", "Epic Games overlay"),
		("SpecialK64.dll", "Special K"),
		("ReShade64.dll", "ReShade")
	};

	public static IReadOnlyList<string> ResolveModules(IEnumerable<string> paths)
	{
		HashSet<string> items = new HashSet<string>(paths.Select((string path) => Path.GetFileName(path)), StringComparer.OrdinalIgnoreCase);
		List<string> list = new List<string>();
		list.AddRange(from k in _overlayModules
					  where items.Contains(k.File)
					  select k.Program + " (" + k.File + ")");
		return list.AsReadOnly();
	}
}
