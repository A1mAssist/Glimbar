using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Clipboard;

namespace Glimbar.Services.Integrations;

internal sealed class ExtensionFileCleanup(string storeDirectory)
{
	private readonly string _root = Path.GetFullPath(storeDirectory);
	private readonly Lock _gate = new();
	private readonly Dictionary<string, object> _pending = new(StringComparer.OrdinalIgnoreCase);

	// An install can reuse the same folder before the previous WebView finishes unloading.
	internal void CancelRemoval(string folder)
	{
		lock (_gate) _pending.Remove(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
	}

	internal async Task DeleteAfterUnloadAsync(BrowserExtension extension, Task unloadDelay)
	{
		if (extension.Id != ChromeExtensionUrl.ExtractExtensionId(extension.Id)) return;
		try
		{
			string path = Path.Combine(_root, extension.Id);
			string configured = Path.TrimEndingDirectorySeparator(Path.GetFullPath(extension.Folder));
			if (!path.Equals(configured, StringComparison.OrdinalIgnoreCase)) return;

			var removal = new object();
			lock (_gate) _pending[path] = removal;
			await unloadDelay.ConfigureAwait(false);
			lock (_gate)
			{
				if (!_pending.TryGetValue(path, out var current) || current != removal) return;
				_pending.Remove(path);
				if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
			}
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
		{
			AppLogger.Log("Extension files: " + error.Message);
		}
	}
}
