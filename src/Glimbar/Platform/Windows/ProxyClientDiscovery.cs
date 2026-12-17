using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Proxy;

namespace Glimbar.Platform.Windows;

internal static class ProxyClientDiscovery
{
	private const string PipePrefix = @"\\.\pipe\";

	public static IReadOnlyList<ProxyConnection> Discover(string? manualAddress, string? manualSecret)
	{
		List<ProxyConnection> connections = new();
		string manualSecretValue = manualSecret?.Trim() ?? "";
		string? normalizedManual = ProxyConfigParser.NormalizeControllerAddress(manualAddress);
		if (normalizedManual is not null)
			connections.Add(new(ProxyClientKind.Compatible, ProxyTransport.Http, normalizedManual, manualSecretValue));

		string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
		DiscoverVerge(connections, Path.Combine(appData, "io.github.clash-verge-rev.clash-verge-rev"), manualSecretValue);
		DiscoverParty(connections, Path.Combine(appData, "mihomo-party"), manualSecretValue);
		DiscoverNyanpasu(connections, Path.Combine(appData, "Clash Nyanpasu", "config"), manualSecretValue);
		DiscoverFlClash(connections, appData, manualSecretValue);
		return connections
			.GroupBy(connection => (connection.Client, connection.Transport, connection.Address), StringTupleComparer.Instance)
			.Select(group => group.First())
			.ToArray();
	}

	public static string DescribeEndpoint(ProxyConnection connection) =>
		connection.Transport == ProxyTransport.NamedPipe ? "local pipe" : connection.Address;

	private static void DiscoverVerge(List<ProxyConnection> connections, string directory, string fallbackSecret)
	{
		string? settings = ReadTextIfExists(Path.Combine(directory, "verge.yaml"));
		if (settings is not null && ProxyConfigParser.ParseVergeControllerEnabled(settings))
		{
			AddHttpConfig(connections, ProxyClientKind.ClashVergeRev,
				ReadTextIfExists(Path.Combine(directory, "clash-verge.yaml")));
			AddHttpConfig(connections, ProxyClientKind.ClashVergeRev,
				ReadTextIfExists(Path.Combine(directory, "config.yaml")));
		}

		string[] pipes = EnumeratePipeNames();
		foreach (string pipe in pipes
			.Where(name => name.StartsWith("verge-mihomo-production-", StringComparison.OrdinalIgnoreCase)
				|| name.StartsWith("verge-mihomo-sidecar-", StringComparison.OrdinalIgnoreCase))
			.OrderBy(name => name.StartsWith("verge-mihomo-production-", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
		{
			connections.Add(new(ProxyClientKind.ClashVergeRev, ProxyTransport.NamedPipe, pipe, ""));
		}
	}

	private static void DiscoverParty(List<ProxyConnection> connections, string directory, string fallbackSecret)
	{
		AddHttpConfig(connections, ProxyClientKind.ClashParty,
			ReadTextIfExists(Path.Combine(directory, "mihomo.yaml")), fallbackSecret);
		AddHttpConfig(connections, ProxyClientKind.ClashParty,
			ReadTextIfExists(Path.Combine(directory, "work", "config.yaml")), fallbackSecret);

		string[] pipes = EnumeratePipeNames();
		foreach (string pipe in pipes
			.Where(name => name.StartsWith(@"MihomoParty\mihomo-", StringComparison.OrdinalIgnoreCase))
			.OrderBy(name => name.StartsWith(@"MihomoParty\mihomo-user-", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
		{
			connections.Add(new(ProxyClientKind.ClashParty, ProxyTransport.NamedPipe, pipe, ""));
		}
	}

	private static void DiscoverNyanpasu(List<ProxyConnection> connections, string directory, string fallbackSecret)
	{
		string? yaml = ReadTextIfExists(Path.Combine(directory, "clash-config.yaml"));
		if (yaml is null)
			return;
		NyanpasuConfig config = ProxyConfigParser.ParseNyanpasuConfig(yaml);
		if (config.Address.Length > 0)
		{
			connections.Add(new(ProxyClientKind.ClashNyanpasu, ProxyTransport.Http,
				config.Address, config.Secret.Length > 0 ? config.Secret : fallbackSecret));
		}
	}

	private static void DiscoverFlClash(List<ProxyConnection> connections, string appData, string fallbackSecret)
	{
		string[] directories =
		[
			Path.Combine(appData, "com.follow", "clash"),
			Path.Combine(appData, "com.follow.clash")
		];
		foreach (string directory in directories)
		{
			string? json = ReadTextIfExists(Path.Combine(directory, "shared_preferences.json"));
			if (json is null)
				continue;
			ProxyHttpConfig config = ProxyConfigParser.ParseFlClashPreferences(json);
			if (config.Address.Length == 0)
				continue;
			connections.Add(new(ProxyClientKind.FlClash, ProxyTransport.Http,
				config.Address, config.Secret.Length > 0 ? config.Secret : fallbackSecret));
		}
	}

	private static void AddHttpConfig(
		List<ProxyConnection> connections,
		ProxyClientKind client,
		string? yaml,
		string fallbackSecret = "")
	{
		if (yaml is null)
			return;
		ProxyHttpConfig config = ProxyConfigParser.ParseClashController(yaml);
		if (config.Address.Length == 0)
			return;
		string address = ProxyConfigParser.NormalizeControllerAddress(config.Address) ?? "";
		if (address.Length == 0)
			return;
		string secret = config.Secret.Length > 0 ? config.Secret : fallbackSecret;
		connections.Add(new(client, ProxyTransport.Http, address, secret));
	}

	private static string[] EnumeratePipeNames()
	{
		if (!OperatingSystem.IsWindows())
			return Array.Empty<string>();
		try
		{
			List<string> names = new();
			foreach (string raw in Directory.GetFiles(@"\\.\pipe\"))
			{
				string name = raw.StartsWith(PipePrefix, StringComparison.OrdinalIgnoreCase)
					? raw[PipePrefix.Length..]
					: raw;
				if (name.Length > 0)
					names.Add(name);
			}
			return names.ToArray();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
		{
			return Array.Empty<string>();
		}
	}

	private static string? ReadTextIfExists(string path)
	{
		try
		{
			return File.Exists(path) ? File.ReadAllText(path) : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private sealed class StringTupleComparer : IEqualityComparer<(ProxyClientKind, ProxyTransport, string)>
	{
		public static StringTupleComparer Instance { get; } = new();

		public bool Equals((ProxyClientKind, ProxyTransport, string) x, (ProxyClientKind, ProxyTransport, string) y) =>
			x.Item1 == y.Item1 && x.Item2 == y.Item2
			&& string.Equals(x.Item3, y.Item3, StringComparison.OrdinalIgnoreCase);

		public int GetHashCode((ProxyClientKind, ProxyTransport, string) obj) =>
			HashCode.Combine(obj.Item1, obj.Item2, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item3));
	}
}
