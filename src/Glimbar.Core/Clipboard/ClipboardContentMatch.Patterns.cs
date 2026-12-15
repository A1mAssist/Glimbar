using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Clipboard;

public partial record struct ClipboardContentMatch
{
	private const string HexColourPattern = "^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$";
	private const RegexOptions HexColourOptions = RegexOptions.CultureInvariant;

	[GeneratedRegex(HexColourPattern, HexColourOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex HexColourSourceGenerated();

	private const string RgbFunctionPattern = "^rgba?\\(\\s*(\\d{1,3})\\s*,\\s*(\\d{1,3})\\s*,\\s*(\\d{1,3})\\s*(?:,\\s*[\\d.]+\\s*)?\\)$";
	private const RegexOptions RgbFunctionOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

	[GeneratedRegex(RgbFunctionPattern, RgbFunctionOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex RgbFunctionSourceGenerated();

	private const string WindowsPathPattern = "^(?:[a-zA-Z]:\\\\|\\\\\\\\[^\\\\]+\\\\)[^\\r\\n<>\"|?*]*$";
	private const RegexOptions WindowsPathOptions = RegexOptions.CultureInvariant;

	[GeneratedRegex(WindowsPathPattern, WindowsPathOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex WindowsPathSourceGenerated();

	private static readonly Regex _hexColourRegex = RegexDefaultMatchTimeout.Preserve(
		HexColourPattern, HexColourOptions, HexColourSourceGenerated(), RegexDefaultMatchTimeout.Value);

	private static readonly Regex _rgbFunctionRegex = RegexDefaultMatchTimeout.Preserve(
		RgbFunctionPattern, RgbFunctionOptions, RgbFunctionSourceGenerated(), RegexDefaultMatchTimeout.Value);

	private static readonly Regex _windowsPathRegex = RegexDefaultMatchTimeout.Preserve(
		WindowsPathPattern, WindowsPathOptions, WindowsPathSourceGenerated(), RegexDefaultMatchTimeout.Value);
}
