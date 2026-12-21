using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TrayIconPictureCacheTests
{
	private static byte[] Png(byte marker) =>
		[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, marker];

	[Fact]
	public void ExecutableKeyIsNormalizedAndNeedsAFullPath()
	{
		Assert.Equal(@"exe:c:\program files\tencent\qqnt\qq.exe", TrayIconPictureCache.BuildExecutableKey(@"C:/Program Files/Tencent/QQNT/QQ.exe"));
		Assert.Null(TrayIconPictureCache.BuildExecutableKey("QQ.exe"));
		Assert.Null(TrayIconPictureCache.BuildExecutableKey("  "));
	}

	[Fact]
	public void PicturesSurviveSerializationRoundTrip()
	{
		var cache = new TrayIconPictureCache();
		string primary = TaskbarAppKeyParser.BuildTrayIconKey("QQ.exe", Guid.Empty, 3);
		string executable = TrayIconPictureCache.BuildExecutableKey(@"C:\Program Files\Tencent\QQNT\QQ.exe")!;
		Assert.True(cache.Put(primary, Png(1)));
		Assert.True(cache.Put(executable, Png(2)));

		TrayIconPictureCache restored = TrayIconPictureCache.Parse(cache.Serialize());

		Assert.Equal(2, restored.Count);
		Assert.Equal(Png(1), restored.Find(primary, null));
		Assert.Equal(Png(2), restored.Find("file:qq.exe|9", executable));
	}

	[Fact]
	public void PrimaryKeyWinsOverTheExecutableAlias()
	{
		var cache = new TrayIconPictureCache();
		string primary = TaskbarAppKeyParser.BuildTrayIconKey("QQ.exe", Guid.Empty, 3);
		string executable = TrayIconPictureCache.BuildExecutableKey(@"C:\Program Files\Tencent\QQNT\QQ.exe")!;
		cache.Put(primary, Png(1));
		cache.Put(executable, Png(2));

		Assert.Equal(Png(1), cache.Find(primary, executable));
	}

	[Fact]
	public void ExecutableAliasCoversAChangedIconId()
	{
		var cache = new TrayIconPictureCache();
		string executable = TrayIconPictureCache.BuildExecutableKey(@"C:\Program Files\Tencent\QQNT\QQ.exe")!;
		cache.Put(executable, Png(7));

		Assert.Equal(Png(7), cache.Find("file:qq.exe|0", executable));
	}

	[Fact]
	public void MissingOrCorruptPicturesAreIgnoredForSnapshotFallback()
	{
		TrayIconPictureCache cache = TrayIconPictureCache.Parse(
		[
			"file:qq.exe|3\tnot-base64!",
			"file:qq.exe|3\t" + Convert.ToBase64String([1, 2, 3, 4, 5, 6, 7, 8, 9]),
			"no separator",
		]);

		Assert.Equal(0, cache.Count);
		Assert.Null(cache.Find("file:qq.exe|3", null));
		Assert.False(cache.Put("file:qq.exe|3", [1, 2, 3]));
	}

	[Fact]
	public void MoreThanTheLimitKeepsTheNewestEntries()
	{
		var cache = new TrayIconPictureCache();
		for (int index = 0; index < TrayIconPictureCache.MaxEntries + 5; index++)
		{
			Assert.True(cache.Put($"file:tray{index}.exe|1", Png((byte)index)));
		}

		Assert.Equal(TrayIconPictureCache.MaxEntries, cache.Count);
		Assert.Null(cache.Find("file:tray0.exe|1", null));
		Assert.NotNull(cache.Find($"file:tray{TrayIconPictureCache.MaxEntries + 4}.exe|1", null));
	}

	[Fact]
	public void UpdatingAPictureMovesItToTheNewestPosition()
	{
		var cache = new TrayIconPictureCache();
		for (int index = 0; index < TrayIconPictureCache.MaxEntries; index++)
		{
			cache.Put($"file:tray{index}.exe|1", Png((byte)index));
		}

		Assert.True(cache.Put("file:tray0.exe|1", Png(99)));
		Assert.True(cache.Put("file:new.exe|1", Png(100)));

		Assert.Equal(TrayIconPictureCache.MaxEntries, cache.Count);
		Assert.Equal(Png(99), cache.Find("file:tray0.exe|1", null));
		Assert.Null(cache.Find("file:tray1.exe|1", null));
	}
}
