using System.IO;
using Glimbar.Core.Clipboard;
using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

public sealed class ExtensionFileCleanupTests : IDisposable
{
	private const string Id = "abcdefghijklmnopabcdefghijklmnop";
	private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("Glimbar-Extensions-");
	private readonly ExtensionFileCleanup _cleanup;
	private readonly BrowserExtension _extension;

	public ExtensionFileCleanupTests()
	{
		_cleanup = new ExtensionFileCleanup(_root.FullName);
		_extension = new BrowserExtension(Id, "Example", _root.CreateSubdirectory(Id).FullName);
	}

	[Fact]
	public async Task StoreFolderRemainsUntilTheUnloadDelayEnds()
	{
		var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var removal = _cleanup.DeleteAfterUnloadAsync(_extension, delay.Task);
		Assert.True(Directory.Exists(_extension.Folder));
		delay.SetResult();
		await removal;
		Assert.False(Directory.Exists(_extension.Folder));
	}

	[Fact]
	public async Task ReinstallCancelsThePreviousRemovalEvenIfThePathCasingChanges()
	{
		var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var removal = _cleanup.DeleteAfterUnloadAsync(_extension, delay.Task);
		_cleanup.CancelRemoval(_extension.Folder.ToUpperInvariant() + Path.DirectorySeparatorChar);
		delay.SetResult();
		await removal;
		Assert.True(Directory.Exists(_extension.Folder));
	}

	[Fact]
	public async Task OlderRemovalCannotConsumeANewerRemovalOfTheSameExtension()
	{
		var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var oldRemoval = _cleanup.DeleteAfterUnloadAsync(_extension, first.Task);
		var newRemoval = _cleanup.DeleteAfterUnloadAsync(_extension, second.Task);
		first.SetResult();
		await oldRemoval;
		Assert.True(Directory.Exists(_extension.Folder));
		second.SetResult();
		await newRemoval;
		Assert.False(Directory.Exists(_extension.Folder));
	}

	[Fact]
	public async Task UnpackedFoldersAndMismatchedStoreIdsAreRetained()
	{
		await _cleanup.DeleteAfterUnloadAsync(_extension with { Id = "folder-" + Id }, Task.CompletedTask);
		await _cleanup.DeleteAfterUnloadAsync(_extension with { Id = new string('a', 32) }, Task.CompletedTask);
		Assert.True(Directory.Exists(_extension.Folder));
	}

	public void Dispose()
	{
		if (Directory.Exists(_extension.Folder)) Directory.Delete(_extension.Folder);
		_root.Delete();
	}
}
