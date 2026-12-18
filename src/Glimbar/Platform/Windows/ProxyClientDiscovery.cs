using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.Core.Proxy;

namespace Glimbar.Platform.Windows;

internal static class ProxyClientDiscovery
{
	private readonly record struct CachedController(long Length, long LastWriteTicks, long CreationTicks, ProxyHttpConfig Config);

	private readonly record struct CachedFlag(long Length, long LastWriteTicks, long CreationTicks, bool Enabled);

	private enum CachedConfigKind
	{
		ClashYaml,
		NyanpasuYaml,
		FlClashJson,
	}

	private static readonly object ConfigCacheLock = new();
	private static readonly Dictionary<string, CachedController> ControllerCache = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, CachedFlag> FlagCache = new(StringComparer.OrdinalIgnoreCase);

	public static IReadOnlyList<ProxyConnection> Discover(string? manualAddress, string? manualSecret)
	{
		List<ProxyConnection> connections = new();
		string manualSecretValue = manualSecret?.Trim() ?? "";
		string? normalizedManual = ProxyConfigParser.NormalizeControllerAddress(manualAddress);
		if (normalizedManual is not null)
			connections.Add(new(ProxyClientKind.Compatible, ProxyTransport.Http, normalizedManual, manualSecretValue));

		EnumeratePipeGroups(out List<string> vergeProduction, out List<string> vergeSidecar,
			out List<string> partyUser, out List<string> partyOther);
		string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
		DiscoverVerge(connections, Path.Combine(appData, "io.github.clash-verge-rev.clash-verge-rev"), manualSecretValue,
			vergeProduction, vergeSidecar);
		DiscoverParty(connections, Path.Combine(appData, "mihomo-party"), manualSecretValue, partyUser, partyOther);
		DiscoverNyanpasu(connections, Path.Combine(appData, "Clash Nyanpasu", "config"), manualSecretValue);
		DiscoverFlClash(connections, appData, manualSecretValue);
		HashSet<(ProxyClientKind, ProxyTransport, string)> seen = new(StringTupleComparer.Instance);
		ProxyConnection[] unique = new ProxyConnection[connections.Count];
		int count = 0;
		foreach (ProxyConnection connection in connections)
		{
			if (seen.Add((connection.Client, connection.Transport, connection.Address)))
				unique[count++] = connection;
		}
		if (count != unique.Length)
			Array.Resize(ref unique, count);
		return unique;
	}

	public static string DescribeEndpoint(ProxyConnection connection) =>
		connection.Transport == ProxyTransport.NamedPipe ? "local pipe" : connection.Address;

	private static void DiscoverVerge(List<ProxyConnection> connections, string directory, string fallbackSecret,
		List<string> productionPipes, List<string> sidecarPipes)
	{
		if (ReadCachedVergeControllerEnabled(Path.Combine(directory, "verge.yaml")))
		{
			AddCachedHttpConfig(connections, ProxyClientKind.ClashVergeRev,
				Path.Combine(directory, "clash-verge.yaml"), "");
			AddCachedHttpConfig(connections, ProxyClientKind.ClashVergeRev,
				Path.Combine(directory, "config.yaml"), "");
		}

		foreach (string pipe in productionPipes)
			connections.Add(new(ProxyClientKind.ClashVergeRev, ProxyTransport.NamedPipe, pipe, ""));
		foreach (string pipe in sidecarPipes)
			connections.Add(new(ProxyClientKind.ClashVergeRev, ProxyTransport.NamedPipe, pipe, ""));
	}

	private static void DiscoverParty(List<ProxyConnection> connections, string directory, string fallbackSecret,
		List<string> userPipes, List<string> otherPipes)
	{
		AddCachedHttpConfig(connections, ProxyClientKind.ClashParty,
			Path.Combine(directory, "mihomo.yaml"), fallbackSecret);
		AddCachedHttpConfig(connections, ProxyClientKind.ClashParty,
			Path.Combine(directory, "work", "config.yaml"), fallbackSecret);

		foreach (string pipe in userPipes)
			connections.Add(new(ProxyClientKind.ClashParty, ProxyTransport.NamedPipe, pipe, ""));
		foreach (string pipe in otherPipes)
			connections.Add(new(ProxyClientKind.ClashParty, ProxyTransport.NamedPipe, pipe, ""));
	}

	private static void DiscoverNyanpasu(List<ProxyConnection> connections, string directory, string fallbackSecret)
	{
		if (!TryReadCachedController(Path.Combine(directory, "clash-config.yaml"), CachedConfigKind.NyanpasuYaml,
			out ProxyHttpConfig config))
			return;
		string address = ProxyConfigParser.NormalizeControllerAddress(config.Address) ?? "";
		if (address.Length == 0)
			return;
		connections.Add(new(ProxyClientKind.ClashNyanpasu, ProxyTransport.Http,
			address, config.Secret.Length > 0 ? config.Secret : fallbackSecret));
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
			if (!TryReadCachedController(Path.Combine(directory, "shared_preferences.json"), CachedConfigKind.FlClashJson,
				out ProxyHttpConfig config))
				continue;
			string address = ProxyConfigParser.NormalizeControllerAddress(config.Address) ?? "";
			if (address.Length == 0)
				continue;
			connections.Add(new(ProxyClientKind.FlClash, ProxyTransport.Http,
				address, config.Secret.Length > 0 ? config.Secret : fallbackSecret));
		}
	}

	private static void AddCachedHttpConfig(
		List<ProxyConnection> connections,
		ProxyClientKind client,
		string path,
		string fallbackSecret = "")
	{
		if (!TryReadCachedController(path, out ProxyHttpConfig config) || config.Address.Length == 0)
			return;
		string address = ProxyConfigParser.NormalizeControllerAddress(config.Address) ?? "";
		if (address.Length == 0)
			return;
		string secret = config.Secret.Length > 0 ? config.Secret : fallbackSecret;
		connections.Add(new(client, ProxyTransport.Http, address, secret));
	}

	private static bool ReadCachedVergeControllerEnabled(string path)
	{
		if (!TryGetFileStamp(path, out long length, out long lastWriteTicks, out long creationTicks))
			return false;
		lock (ConfigCacheLock)
		{
			if (FlagCache.TryGetValue(path, out CachedFlag cached)
				&& cached.Length == length && cached.LastWriteTicks == lastWriteTicks && cached.CreationTicks == creationTicks)
				return cached.Enabled;
		}
		string? yaml = ReadTextIfExists(path);
		if (yaml is null || !TryGetFileStamp(path, out length, out lastWriteTicks, out creationTicks))
			return false;
		bool enabled = ProxyConfigParser.ParseVergeControllerEnabled(yaml);
		lock (ConfigCacheLock)
			FlagCache[path] = new CachedFlag(length, lastWriteTicks, creationTicks, enabled);
		return enabled;
	}

	private static bool TryReadCachedController(string path, out ProxyHttpConfig config)
	{
		return TryReadCachedController(path, CachedConfigKind.ClashYaml, out config);
	}

	private static bool TryReadCachedController(string path, CachedConfigKind kind, out ProxyHttpConfig config)
	{
		config = default;
		if (!TryGetFileStamp(path, out long length, out long lastWriteTicks, out long creationTicks))
			return false;
		lock (ConfigCacheLock)
		{
			if (ControllerCache.TryGetValue(path, out CachedController cached)
				&& cached.Length == length && cached.LastWriteTicks == lastWriteTicks && cached.CreationTicks == creationTicks)
			{
				config = cached.Config;
				return true;
			}
		}
		string? yaml = ReadTextIfExists(path);
		if (yaml is null || !TryGetFileStamp(path, out length, out lastWriteTicks, out creationTicks))
			return false;
		config = kind switch
		{
			CachedConfigKind.NyanpasuYaml => ToHttpConfig(ProxyConfigParser.ParseNyanpasuConfig(yaml)),
			CachedConfigKind.FlClashJson => ProxyConfigParser.ParseFlClashPreferences(yaml),
			_ => ProxyConfigParser.ParseClashController(yaml),
		};
		lock (ConfigCacheLock)
			ControllerCache[path] = new CachedController(length, lastWriteTicks, creationTicks, config);
		return true;
	}

	private static ProxyHttpConfig ToHttpConfig(NyanpasuConfig config) => new(config.Address, config.Secret);

	private static bool TryGetFileStamp(string path, out long length, out long lastWriteTicks, out long creationTicks)
	{
		length = 0;
		lastWriteTicks = 0;
		creationTicks = 0;
		try
		{
			FileInfo file = new(path);
			if (!file.Exists)
				return false;
			length = file.Length;
			lastWriteTicks = file.LastWriteTimeUtc.Ticks;
			creationTicks = file.CreationTimeUtc.Ticks;
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
		{
			return false;
		}
	}

	private static unsafe void EnumeratePipeGroups(
		out List<string> vergeProduction,
		out List<string> vergeSidecar,
		out List<string> partyUser,
		out List<string> partyOther)
	{
		vergeProduction = new List<string>();
		vergeSidecar = new List<string>();
		partyUser = new List<string>();
		partyOther = new List<string>();
		if (!OperatingSystem.IsWindows())
			return;
		const int FileNameOffset = 44;
		const int FindDataBytes = 600;
		byte* buffer = stackalloc byte[FindDataBytes];
		nint handle = FindFirstFileExW(@"\\.\pipe\*", FindExInfoBasic, (nint)buffer,
			FindExSearchNameMatch, 0, FindFirstExLargeFetch);
		if (handle == -1 || handle == 0)
			return;
		try
		{
			do
			{
				ReadOnlySpan<char> nameSpan = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)(buffer + FileNameOffset));
				if (nameSpan.StartsWith("verge-mihomo-production-", StringComparison.OrdinalIgnoreCase))
					vergeProduction.Add(nameSpan.ToString());
				else if (nameSpan.StartsWith("verge-mihomo-sidecar-", StringComparison.OrdinalIgnoreCase))
					vergeSidecar.Add(nameSpan.ToString());
				if (nameSpan.StartsWith(@"MihomoParty\mihomo-user-", StringComparison.OrdinalIgnoreCase))
					partyUser.Add(nameSpan.ToString());
				else if (nameSpan.StartsWith(@"MihomoParty\mihomo-", StringComparison.OrdinalIgnoreCase))
					partyOther.Add(nameSpan.ToString());
			}
			while (FindNextFileW(handle, (nint)buffer));
		}
		finally
		{
			FindClose(handle);
		}
	}

	private const int FindExInfoBasic = 1;
	private const int FindExSearchNameMatch = 0;
	private const uint FindFirstExLargeFetch = 2;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint FindFirstFileExW(string fileName, int infoLevelId, nint findData,
		int searchOp, nint searchFilter, uint flags);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool FindNextFileW(nint findHandle, nint findData);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool FindClose(nint findHandle);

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
