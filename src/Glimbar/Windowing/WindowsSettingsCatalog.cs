using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal static class WindowsSettingsCatalog
{
	private const string _settingsRegistryPath = "ImmersiveControlPanel\\Settings";

	private const string _settingsPagePattern = "AllSystemSettings_*.xml";

	[DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "SHLoadIndirectString", ExactSpelling = true)]
	private static extern int ShLoadIndirectString(string source, StringBuilder buffer, int capacity, nint reserved);

	public static IReadOnlyList<SettingsPage> LoadPages()
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ImmersiveControlPanel\\Settings");
		List<XDocument> list = new List<XDocument>();
		try
		{
			foreach (string item in Directory.EnumerateFiles(path, "AllSystemSettings_*.xml"))
			{
				try
				{
					list.Add(XDocument.Load(item));
				}
				catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is XmlException)
				{
					AppLogger.Log($"Start: Windows' settings list {Path.GetFileName(item)} did not read ({exception.GetType().Name})");
				}
			}
		}
		catch (Exception readError) when (readError is IOException || readError is UnauthorizedAccessException)
		{
			AppLogger.Log("Start: no list of Windows' settings (" + readError.GetType().Name + ")");
			return Array.Empty<SettingsPage>();
		}
		StringBuilder resourceBuffer = new StringBuilder(1024);
		IReadOnlyList<SettingsPage> readOnlyList = SettingsPageIndex.CreateIndex(list, (string resourcePath) =>
		{
			resourceBuffer.Clear();
			return (ShLoadIndirectString(resourcePath, resourceBuffer, resourceBuffer.Capacity, 0) != 0 || resourceBuffer.Length <= 0) ? null : resourceBuffer.ToString();
		});
		AppLogger.Log($"Start: {readOnlyList.Count} of Windows' settings read from {list.Count} lists in {stopwatch.ElapsedMilliseconds} ms");
		return readOnlyList;
	}
}
