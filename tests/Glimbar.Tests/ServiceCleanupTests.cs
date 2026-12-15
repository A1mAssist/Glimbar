using System.Diagnostics;
using System.IO;
using System.Reflection;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

// AppLogger.Sink is shared by the process. Keep captures isolated from other tests.
[CollectionDefinition(nameof(ServiceLogCollection), DisableParallelization = true)]
public sealed class ServiceLogCollection;

internal sealed class ServiceLogCapture : IDisposable
{
	private readonly Action<string>? _previous = AppLogger.Sink;
	public List<string> Messages { get; } = [];

	public ServiceLogCapture() => AppLogger.Sink = Messages.Add;
	public void Dispose() => AppLogger.Sink = _previous;
}

[Collection(nameof(ServiceLogCollection))]
public sealed class ServiceCleanupTests
{
	private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	[Fact]
	public void DownloadWatcherReleasesItsReferenceAfterADisposalFailure()
	{
		using var log = new ServiceLogCapture();
		var service = new DownloadFolderWatcher();
		var watcher = new TestWatcher(fail: true);
		var field = typeof(DownloadFolderWatcher).GetField("_watcher", PrivateInstance);
		Assert.NotNull(field);
		field.SetValue(service, watcher);

		service.Dispose();
		service.Dispose();

		Assert.Null(field.GetValue(service));
		Assert.Equal(1, watcher.Attempts);
		Assert.Contains("Download watcher disposal failed", Assert.Single(log.Messages));
	}

	[Fact]
	public void ExportWatcherContinuesDisposingOtherFoldersAfterOneFailure()
	{
		using var log = new ServiceLogCapture();
		using var service = new ExportFolderWatcher(Stopwatch.StartNew());
		var watchers = Assert.IsType<List<FileSystemWatcher>>(
			typeof(ExportFolderWatcher).GetField("_watchers", PrivateInstance)?.GetValue(service));
		var first = new TestWatcher(fail: true);
		var second = new TestWatcher(fail: false);
		watchers.AddRange([first, second]);

		service.SetWatchFolders([]);

		Assert.Equal(1, first.Attempts);
		Assert.Equal(1, second.Attempts);
		Assert.Empty(watchers);
		Assert.Contains("Export watcher disposal failed", Assert.Single(log.Messages));
	}

	private sealed class TestWatcher(bool fail) : FileSystemWatcher
	{
		public int Attempts { get; private set; }

		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
			if (disposing)
			{
				Attempts++;
				if (fail) throw new IOException("Simulated watcher shutdown failure");
			}
		}
	}
}
