using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace Glimbar.Platform.Windows;

internal static class NotifyEndpointClient
{
	private const int DefaultPort = 47823;

	public static bool TrySendNotification(string title, string body, int port = DefaultPort)
	{
		return TrySend(port, $"/notify?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}");
	}

	public static bool TrySetTile(
		string id,
		string title,
		string value,
		string detail,
		string state,
		int port = DefaultPort)
	{
		return TrySend(port,
			$"/tile?id={Uri.EscapeDataString(id)}&title={Uri.EscapeDataString(title)}" +
			$"&value={Uri.EscapeDataString(value)}&detail={Uri.EscapeDataString(detail)}" +
			$"&state={Uri.EscapeDataString(state)}");
	}

	public static bool TryRemoveTile(string id, int port = DefaultPort)
	{
		return TrySend(port, $"/tile?id={Uri.EscapeDataString(id)}&remove=1");
	}

	public static bool TryOpenWebsite(string site, int port = DefaultPort)
	{
		return TrySend(port, $"/web?site={Uri.EscapeDataString(site)}");
	}

	public static bool TryAddToShelf(string path, int port = DefaultPort)
	{
		return TrySend(port, $"/shelf?path={Uri.EscapeDataString(Path.GetFullPath(path))}");
	}

	private static bool TrySend(int port, string pathAndQuery)
	{
		try
		{
			using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
			using HttpResponseMessage response = client.GetAsync($"http://127.0.0.1:{port}{pathAndQuery}")
				.GetAwaiter().GetResult();
			if (response.IsSuccessStatusCode)
			{
				return true;
			}

			Console.Error.WriteLine($"Glimbar refused the request: {(int)response.StatusCode}");
			return false;
		}
		catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
		{
			Console.Error.WriteLine("Glimbar is not running, or the notify endpoint is off in its settings.");
			return false;
		}
	}
}
