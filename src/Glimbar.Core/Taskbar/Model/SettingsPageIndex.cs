using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class SettingsPageIndex
{
	public const int DefaultMaxResults = 5;
	public const int MinQueryLength = 2;
	private const string SettingsSuffix = "settings";

	private static readonly Dictionary<string, string> PreferredPolicies = new(StringComparer.OrdinalIgnoreCase)
	{
		["SettingsPagePowerAndBattery"] = "powersleep",
		["SettingsPageAudio"] = "sound",
		["SettingsPageTimeRegionLanguage"] = "regionlanguage",
		["SettingsPageTimeRegionKeyboard"] = "keyboard",
		["SettingsPageTimeRegionSpelling"] = "typing",
		["SettingsPageStorageSenseStorageOverview"] = "storagesense",
		["SettingsPageOtherUsers"] = "otherusers",
		["SettingsPageRationalizedSearchSettings"] = "search"
	};

	public static string? GetPageLink(string pageId, string? policyIds)
	{
		string[] policies = SplitValues(policyIds);
		if (policies.Length == 0)
		{
			return null;
		}

		string policy = PreferredPolicies.TryGetValue(pageId, out string? preferred) &&
			policies.Contains(preferred, StringComparer.OrdinalIgnoreCase) ? preferred : policies[0];
		return "ms-settings:" + policy;
	}

	/// <summary>Combines Windows settings catalogs into localized, searchable pages in source order.</summary>
	public static IReadOnlyList<SettingsPage> BuildFromXml(
		IReadOnlyList<XDocument> documents, Func<string, string?> resolveResource)
	{
		// A page's first usable policy can appear in a later file than its labels and keywords.
		var linksById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		var descriptions = new List<(string PageId, XElement Information)>();
		foreach (var document in documents)
		{
			foreach (var entry in document.Root?.Elements("SearchableContent") ?? [])
			{
				var path = entry.Element("SettingIdentity")?.Element("SettingPaths")?.Element("Path");
				if (path == null)
				{
					continue;
				}

				string? pageId = path.Element("PageID")?.Value ??
					path.Elements("Node").FirstOrDefault(node => (string?)node.Attribute("Type") == "Page")?.Value;
				if (string.IsNullOrWhiteSpace(pageId))
				{
					continue;
				}

				pageId = pageId.Trim();
				if (!linksById.ContainsKey(pageId) && GetPageLink(pageId, path.Element("PolicyIds")?.Value) is string link)
				{
					linksById.Add(pageId, link);
				}
				if (entry.Element("SettingInformation") is XElement information)
				{
					descriptions.Add((pageId, information));
				}
			}
		}

		var keywordsByPage = new Dictionary<(string Name, string Link), List<string>>();
		var pageOrder = new List<(string Name, string Link)>();
		foreach (var (pageId, information) in descriptions)
		{
			if (!linksById.TryGetValue(pageId, out string? link))
			{
				continue;
			}

			string? name = ResolveText(information.Element("Description"));
			if (string.IsNullOrWhiteSpace(name))
			{
				continue;
			}

			var key = (name.Trim(), link);
			if (!keywordsByPage.TryGetValue(key, out var keywords))
			{
				keywords = [];
				keywordsByPage.Add(key, keywords);
				pageOrder.Add(key);
			}
			keywords.AddRange(SplitValues(ResolveText(information.Element("HighKeywords"))));
			keywords.AddRange(SplitValues(ResolveText(information.Element("Keywords"))));
		}

		return pageOrder.Select(key => new SettingsPage(key.Name, key.Link,
			keywordsByPage[key].Distinct(StringComparer.OrdinalIgnoreCase).ToList().AsReadOnly()))
			.ToList().AsReadOnly();

		string? ResolveText(XElement? field)
		{
			string? text = field?.Value;
			if (string.IsNullOrWhiteSpace(text))
			{
				return null;
			}
			return text.StartsWith('@') ? resolveResource(text) : text;
		}
	}

	private static string[] SplitValues(string? values) =>
		values?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

	private enum MatchKind
	{
		ExactName,
		NamePrefix,
		ExactKeyword,
		NameTokens,
		NameAndKeywordTokens,
		NameSubstring,
		None
	}

	public static IReadOnlyList<SettingsPage> Search(
		IReadOnlyList<SettingsPage> pages, string query, int maxResults = DefaultMaxResults)
	{
		query = query.Trim();
		if (query.Length < MinQueryLength)
		{
			return Array.Empty<SettingsPage>();
		}

		string[] prefixes = AppNameMatcher.Tokenize(query).ToArray();
		string firstTerm = prefixes.FirstOrDefault() ?? query;
		string normalizedQuery = NormalizeSearchText(query);
		string settingsName = normalizedQuery.EndsWith(SettingsSuffix, StringComparison.Ordinal)
			? normalizedQuery : normalizedQuery + SettingsSuffix;

		return pages.Select(page => (Page: page, Match: RankPage(page)))
			.Where(result => result.Match.Kind != MatchKind.None)
			.OrderBy(result => result.Match.Kind)
			.ThenByDescending(result => result.Match.FirstTermHits)
			.ThenBy(result => result.Page.Name.Length)
			.ThenBy(result => result.Page.Name, StringComparer.CurrentCultureIgnoreCase)
			.Take(maxResults)
			.Select(result => result.Page)
			.ToList().AsReadOnly();

		(MatchKind Kind, int FirstTermHits) RankPage(SettingsPage page)
		{
			string name = NormalizeSearchText(page.Name);
			if (normalizedQuery.Length > 0 && (name == normalizedQuery || name == settingsName))
			{
				return (MatchKind.ExactName, 0);
			}
			if (AppNameMatcher.StartsWithIgnoreCase(page.Name, query) ||
				(normalizedQuery.Length > 0 && name.StartsWith(normalizedQuery, StringComparison.Ordinal)))
			{
				return (MatchKind.NamePrefix, 0);
			}
			if (page.Keywords.Any(keyword => string.Equals(keyword, query, StringComparison.CurrentCultureIgnoreCase) ||
				string.Equals(keyword, query, StringComparison.OrdinalIgnoreCase)))
			{
				return (MatchKind.ExactKeyword, 0);
			}

			var nameTokens = AppNameMatcher.Tokenize(page.Name).ToArray();
			if (AppNameMatcher.MatchesAllTokenPrefixes(nameTokens, prefixes))
			{
				return (MatchKind.NameTokens, 0);
			}
			var keywordTokens = page.Keywords.SelectMany(AppNameMatcher.Tokenize).ToArray();
			if (AppNameMatcher.MatchesAllTokenPrefixes([.. nameTokens, .. keywordTokens], prefixes))
			{
				int hits = keywordTokens.Count(token => AppNameMatcher.StartsWithIgnoreCase(token, firstTerm));
				return (MatchKind.NameAndKeywordTokens, hits);
			}
			return AppNameMatcher.ContainsIgnoreCase(page.Name, query) ? (MatchKind.NameSubstring, 0) : (MatchKind.None, 0);
		}
	}

	private static string NormalizeSearchText(string text) =>
		string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();

	// Entry points used by WindowsSettingsCatalog and the launcher's search view.
	public static IReadOnlyList<SettingsPage> CreateIndex(IReadOnlyList<XDocument> documents, Func<string, string?> resolve) =>
		BuildFromXml(documents, resolve);

	public static IReadOnlyList<SettingsPage> FindPages(
		IReadOnlyList<SettingsPage> pages, string query, int maxResults = DefaultMaxResults) =>
		Search(pages, query, maxResults);
}
