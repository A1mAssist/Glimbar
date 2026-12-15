using System.Linq;

namespace Glimbar.Core.Agents.Activity;

public static class CreativeAppCatalog
{
	private static readonly string[] _creativeAppNames = new string[25]
	{
		"photoshop",
		"lightroom",
		"illustrator",
		"premiere",
		"afterfx",
		"after effects",
		"mediaencoder",
		"resolve",
		"davinci",
		"fusion",
		"captureone",
		"capture one",
		"affinity",
		"photo.exe",
		"designer.exe",
		"gimp",
		"darktable",
		"rawtherapee",
		"krita",
		"blender",
		"nuke",
		"vegas",
		"filmora",
		"capcut",
		"figma"
	};

	public static bool IsCreativeApp(string processName)
	{
		if (string.IsNullOrEmpty(processName))
		{
			return false;
		}
		string text = processName.ToLowerInvariant();
		return _creativeAppNames.Any(text.Contains);
	}

	public static string GetDisplayName(string processName)
	{
		string text = processName.ToLowerInvariant();
		if (text.Contains("photoshop"))
		{
			return "Photoshop";
		}
		if (text.Contains("lightroom"))
		{
			return "Lightroom";
		}
		if (text.Contains("illustrator"))
		{
			return "Illustrator";
		}
		if (text.Contains("premiere"))
		{
			return "Premiere Pro";
		}
		if (text.Contains("afterfx") || text.Contains("after effects"))
		{
			return "After Effects";
		}
		if (text.Contains("mediaencoder"))
		{
			return "Media Encoder";
		}
		if (text.Contains("resolve") || text.Contains("davinci"))
		{
			return "DaVinci Resolve";
		}
		if (text.Contains("capture"))
		{
			return "Capture One";
		}
		if (text.Contains("affinity") || text.Contains("photo.exe") || text.Contains("designer.exe"))
		{
			return "Affinity";
		}
		if (text.Contains("gimp"))
		{
			return "GIMP";
		}
		if (text.Contains("darktable"))
		{
			return "darktable";
		}
		if (text.Contains("rawtherapee"))
		{
			return "RawTherapee";
		}
		if (text.Contains("krita"))
		{
			return "Krita";
		}
		if (text.Contains("blender"))
		{
			return "Blender";
		}
		if (text.Contains("nuke"))
		{
			return "Nuke";
		}
		if (text.Contains("vegas"))
		{
			return "Vegas";
		}
		if (text.Contains("filmora"))
		{
			return "Filmora";
		}
		if (text.Contains("capcut"))
		{
			return "CapCut";
		}
		if (text.Contains("figma"))
		{
			return "Figma";
		}
		return "your editor";
	}
}
