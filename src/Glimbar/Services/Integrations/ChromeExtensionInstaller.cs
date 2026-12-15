using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Clipboard;

namespace Glimbar.Services.Integrations;

internal static class ChromeExtensionInstaller
{
	private const long MaxPackageBytes = 67108864L;

	private const long MaxUnpackedBytes = 268435456L;

	private static readonly HttpClient Client = CreateHttpClient();
	private static readonly ExtensionFileCleanup Cleanup = new(GetExtensionsDirectory());

	public static string GetExtensionsDirectory()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "extensions");
	}

	private static HttpClient CreateHttpClient()
	{
		HttpClient httpClient = new HttpClient();
		httpClient.Timeout = TimeSpan.FromSeconds(60L);
		httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0");
		return httpClient;
	}

	public static async Task<(BrowserExtension? Extension, string Message)> InstallFromStoreAsync(string storeUrl)
	{
		string? extensionId = ChromeExtensionUrl.ExtractExtensionId(storeUrl);
		if (extensionId == null)
		{
			return (Extension: null, Message: "That isn't a Chrome Web Store link. Open the extension's page in the store and copy the address.");
		}
		try
		{
			using HttpResponseMessage response = await Client.GetAsync(ChromeExtensionUrl.BuildCrxDownloadUrl(extensionId, "131.0.0.0"), HttpCompletionOption.ResponseHeadersRead);
			if (!response.IsSuccessStatusCode)
			{
				return (Extension: null, Message: $"The store didn't hand over that extension ({(int)response.StatusCode}).");
			}
			if (response.Content.Headers.ContentLength > MaxPackageBytes)
			{
				return (Extension: null, Message: "That extension is too large to add.");
			}
			byte[]? packageBytes = await ReadPackageAsync(response, MaxPackageBytes);
			if (packageBytes == null)
			{
				return (Extension: null, Message: "That extension is too large to add.");
			}
			int zipOffset = CrxArchiveReader.FindZipOffset(packageBytes);
			if (zipOffset < 0)
			{
				return (Extension: null, Message: "The store sent something that isn't an extension package.");
			}
			string extensionDirectory = Path.Combine(GetExtensionsDirectory(), extensionId);
			Cleanup.CancelRemoval(extensionDirectory);
			if (Directory.Exists(extensionDirectory))
			{
				Directory.Delete(extensionDirectory, recursive: true);
			}
			Directory.CreateDirectory(extensionDirectory);
			using (ZipArchive zipArchive = new ZipArchive(new MemoryStream(packageBytes, zipOffset, packageBytes.Length - zipOffset), ZipArchiveMode.Read))
			{
				ExtractPackage(zipArchive, extensionDirectory);
			}
			string metadataDirectory = Path.Combine(extensionDirectory, "_metadata");
			if (Directory.Exists(metadataDirectory))
			{
				Directory.Delete(metadataDirectory, recursive: true);
			}
			string? extensionName = ReadExtensionName(extensionDirectory);
			if (extensionName == null)
			{
				Directory.Delete(extensionDirectory, recursive: true);
				return (Extension: null, Message: "That package has no extension manifest.");
			}
			AppLogger.Log($"Extension added: {extensionName} ({extensionId})");
			return (Extension: new BrowserExtension(extensionId, extensionName, extensionDirectory), Message: "");
		}
		catch (Exception exception) when (exception is HttpRequestException || exception is TaskCanceledException || exception is IOException || exception is InvalidDataException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Extension download: " + exception.Message);
			return (Extension: null, Message: "Couldn't download it: " + exception.Message);
		}
	}

	private static async Task<byte[]?> ReadPackageAsync(HttpResponseMessage response, long limit)
	{
		await using Stream stream = await response.Content.ReadAsStreamAsync();
		using MemoryStream package = new();
		byte[] buffer = new byte[81920];
		int read;
		while ((read = await stream.ReadAsync(buffer)) > 0)
		{
			if (package.Length + read > limit)
			{
				return null;
			}
			package.Write(buffer, 0, read);
		}
		return package.ToArray();
	}

	public static (BrowserExtension? Extension, string Message) LoadUnpackedExtension(string folder)
	{
		if (File.Exists(Path.Combine(folder, "manifest.json")))
		{
			string? extensionName = ReadExtensionName(folder);
			if (extensionName != null)
			{
				Cleanup.CancelRemoval(folder);
				return (Extension: new BrowserExtension("folder-" + Path.GetFileName(folder.TrimEnd(new char[2] { '\\', '/' })).ToLowerInvariant(), extensionName, folder), Message: "");
			}
		}
		return (Extension: null, Message: "That folder has no extension manifest (manifest.json).");
	}

	// Give WebView time to release its files after the settings update.
	public static Task DeleteStoreFilesAfterUnloadAsync(BrowserExtension extension) =>
		Cleanup.DeleteAfterUnloadAsync(extension, Task.Delay(TimeSpan.FromSeconds(3)));

	public static ShimChange EnsureExtensionShim(string folder)
	{
		ShimChange shimChange = ShimChange.None;
		try
		{
			if (!Path.GetFullPath(folder).StartsWith(Path.GetFullPath(GetExtensionsDirectory()) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
			{
				return ShimChange.None;
			}
			string manifestPath = Path.Combine(folder, "manifest.json");
			if (!File.Exists(manifestPath))
			{
				return ShimChange.None;
			}
			string shimPath = Path.Combine(folder, ExtensionWorkerPatcher.ShimFileName);
			if (!File.Exists(shimPath) || File.ReadAllText(shimPath) != ExtensionWorkerPatcher.ShimSource)
			{
				File.WriteAllText(shimPath, ExtensionWorkerPatcher.ShimSource);
				shimChange = ShimChange.Files;
			}
			string? patchedManifest = ExtensionWorkerPatcher.PatchBackgroundManifest(File.ReadAllText(manifestPath), out string? originalWorkerPath, out string? wrapperPath, out bool isModule);
			if (patchedManifest != null)
			{
				if (originalWorkerPath != null && wrapperPath != null)
				{
					string fullPath = Path.GetFullPath(Path.Combine(folder, wrapperPath.Replace('/', Path.DirectorySeparatorChar)));
					if (!fullPath.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
					{
						return shimChange;
					}
					File.WriteAllText(fullPath, ExtensionWorkerPatcher.BuildWorkerWrapper(originalWorkerPath, isModule));
				}
				File.WriteAllText(manifestPath, patchedManifest);
				shimChange = ShimChange.Manifest;
			}
			foreach (string htmlPath in Directory.EnumerateFiles(folder, "*.html", SearchOption.AllDirectories))
			{
				string? patchedHtml = ExtensionWorkerPatcher.InjectShimIntoHtml(File.ReadAllText(htmlPath));
				if (patchedHtml != null)
				{
					File.WriteAllText(htmlPath, patchedHtml);
					if (shimChange == ShimChange.None)
					{
						shimChange = ShimChange.Files;
					}
				}
			}
			if (shimChange != ShimChange.None)
			{
				AppLogger.Log($"Extension shim put into {Path.GetFileName(folder)} ({shimChange})");
			}
			return shimChange;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Extension shim: " + exception.Message);
			return shimChange;
		}
	}

	private static void ExtractPackage(ZipArchive package, string destination)
	{
		string root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
		long totalUnpackedBytes = 0L;
		foreach (ZipArchiveEntry entry in package.Entries)
		{
			string fullPath = Path.GetFullPath(Path.Combine(destination, entry.FullName));
			if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidDataException("A file in the package points outside its folder.");
			}
			if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
			{
				Directory.CreateDirectory(fullPath);
				continue;
			}
			totalUnpackedBytes += entry.Length;
			if (totalUnpackedBytes > MaxUnpackedBytes)
			{
				throw new InvalidDataException("The package unpacks to more than it should.");
			}
			string parent = Path.GetDirectoryName(fullPath) ?? throw new ArgumentNullException("path");
			Directory.CreateDirectory(parent);
			entry.ExtractToFile(fullPath, overwrite: true);
		}
	}

	private static string? ReadExtensionName(string folder)
	{
		string manifestPath = Path.Combine(folder, "manifest.json");
		if (!File.Exists(manifestPath))
		{
			return null;
		}
		string manifestJson = File.ReadAllText(manifestPath);
		string defaultLocale = ExtensionManifestReader.ReadDefaultLocale(manifestJson);
		return ExtensionManifestReader.ReadExtensionName(manifestJson, (string messageKey) =>
		{
			string messagesPath = Path.Combine(folder, "_locales", defaultLocale, "messages.json");
			return (!File.Exists(messagesPath)) ? null : ExtensionManifestReader.ReadLocalizedMessage(File.ReadAllText(messagesPath), messageKey);
		});
	}
}
