using System.Diagnostics;
using System.IO;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Tests;

public sealed class TrayIconTitleResolverTests
{
	[Theory]
	[InlineData("QQ")]
	[InlineData("ChatGPT")]
	[InlineData("  WhatsApp  ")]
	[InlineData("火绒安全软件")]
	public void NonBlankTitle_IsPreservedUnchanged(string title)
	{
		Assert.Equal(title, TrayIconTitleResolver.Resolve(title, @"C:\Program Files\Tencent\QQNT\QQ.exe"));
		Assert.Equal(title, TrayIconTitleResolver.Resolve(title, null));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("\t\r\n")]
	public void BlankTitleWithoutUsablePath_UsesNoNameFallback(string? title)
	{
		Assert.Equal("(no name)", TrayIconTitleResolver.Resolve(title, null));
		Assert.Equal("(no name)", TrayIconTitleResolver.Resolve(title, ""));
		Assert.Equal("(no name)", TrayIconTitleResolver.Resolve(title, "   "));
	}

	[Fact]
	public void BlankTitleWithMissingFile_UsesFileNameWithoutExtension()
	{
		string missingRoot = Path.Combine(Path.GetTempPath(), "glimbar-missing-" + Guid.NewGuid().ToString("N"));
		Assert.Equal("QQ", TrayIconTitleResolver.Resolve("", Path.Combine(missingRoot, "QQ.exe")));
		Assert.Equal("Weixin", TrayIconTitleResolver.Resolve("   ", Path.Combine(missingRoot, "Weixin.exe")));
		Assert.Equal("Qq", TrayIconTitleResolver.Resolve(null, Path.Combine(missingRoot, "qq.exe")));
		Assert.Equal("Some App", TrayIconTitleResolver.Resolve("\t", Path.Combine(missingRoot, "Some App.exe")));
		Assert.Equal("7-Zip", TrayIconTitleResolver.Resolve("", Path.Combine(missingRoot, "7-Zip.exe")));
		Assert.Equal("QQ", TrayIconTitleResolver.Resolve("", "QQ.exe"));
	}

	[Theory]
	[InlineData("file:qq.exe|3", "Qq")]
	[InlineData("file:QQ.exe|3", "QQ")]
	[InlineData("FILE:QQ.exe|17", "QQ")]
	[InlineData("file:weixin.exe|0", "Weixin")]
	[InlineData("file:7-Zip.exe|1051", "7-Zip")]
	[InlineData("file:qq.exe", "Qq")]
	[InlineData("file:qq|3", "Qq")]
	[InlineData(@"file:C:\Apps\QQ.exe|3", "QQ")]
	[InlineData("file:   |3", "(no name)")]
	[InlineData("file:|3", "(no name)")]
	[InlineData("id:e5768d8b-6936-4f45-b1ad-4c5fb414cb35", "(no name)")]
	public void TrayKeyPaths_ResolveToDisplayableNames(string path, string expected)
	{
		Assert.Equal(expected, TrayIconTitleResolver.Resolve("", path));
	}

	[Theory]
	[InlineData("bad\0path.exe")]
	[InlineData("\0")]
	[InlineData("C:\\<>|\"?*.exe")]
	[InlineData(":::")]
	[InlineData("\\")]
	[InlineData("C:\\folder\\")]
	[InlineData(".exe")]
	[InlineData("...")]
	[InlineData("C:\\Apps\\..")]
	public void UnusablePaths_FallBackWithoutThrowing(string path)
	{
		Assert.Equal("(no name)", TrayIconTitleResolver.Resolve("", path));
	}

	[Fact]
	public void ExistingExecutableWithVersionInfo_UsesFileDescriptionBeforeFileName()
	{
		string tempDirectory = CreateTempDirectory();
		try
		{
			string source = Path.Combine(Environment.SystemDirectory, "cmd.exe");
			string path = Path.Combine(tempDirectory, "tray-generic.exe");
			File.Copy(source, path);
			FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
			string expected = FirstNonEmpty(info.FileDescription, info.ProductName);
			Assert.False(string.IsNullOrEmpty(expected));

			string resolved = TrayIconTitleResolver.Resolve("", path);

			Assert.Equal(expected, resolved);
			Assert.NotEqual("tray-generic", resolved);
		}
		finally
		{
			Directory.Delete(tempDirectory, recursive: true);
		}
	}

	[Fact]
	public void ExistingExecutableWithoutDescription_UsesProductName()
	{
		string? source = null;
		string? expected = null;
		foreach (string candidate in Directory.EnumerateFiles(Environment.SystemDirectory, "*.exe"))
		{
			FileVersionInfo info = FileVersionInfo.GetVersionInfo(candidate);
			if (string.IsNullOrWhiteSpace(info.FileDescription) && !string.IsNullOrWhiteSpace(info.ProductName))
			{
				source = candidate;
				expected = info.ProductName.Trim();
				break;
			}
		}
		Assert.NotNull(source);
		Assert.NotNull(expected);

		string tempDirectory = CreateTempDirectory();
		try
		{
			string path = Path.Combine(tempDirectory, "tray-product.exe");
			File.Copy(source!, path);

			string resolved = TrayIconTitleResolver.Resolve("", path);

			Assert.Equal(expected, resolved);
			Assert.NotEqual("tray-product", resolved);
		}
		finally
		{
			Directory.Delete(tempDirectory, recursive: true);
		}
	}

	[Fact]
	public void ExistingFileWithoutVersionInfo_UsesFileNameWithoutExtension()
	{
		string tempDirectory = CreateTempDirectory();
		try
		{
			string path = Path.Combine(tempDirectory, "Notes.txt");
			File.WriteAllText(path, "not an executable");

			Assert.Equal("Notes", TrayIconTitleResolver.Resolve("", path));
		}
		finally
		{
			Directory.Delete(tempDirectory, recursive: true);
		}
	}

	[Fact]
	public void FallbackTitle_IsCachedByPath()
	{
		string tempDirectory = CreateTempDirectory();
		try
		{
			string source = Path.Combine(Environment.SystemDirectory, "cmd.exe");
			string path = Path.Combine(tempDirectory, "tray-cached.exe");
			File.Copy(source, path);
			FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
			string expected = FirstNonEmpty(info.FileDescription, info.ProductName);
			Assert.False(string.IsNullOrEmpty(expected));
			Assert.Equal(expected, TrayIconTitleResolver.Resolve("", path));

			File.Delete(path);

			Assert.Equal(expected, TrayIconTitleResolver.Resolve("", path));
		}
		finally
		{
			Directory.Delete(tempDirectory, recursive: true);
		}
	}

	private static string CreateTempDirectory()
	{
		string path = Path.Combine(Path.GetTempPath(), "glimbar-tray-title-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(path);
		return path;
	}

	private static string FirstNonEmpty(string? first, string? second)
	{
		string trimmedFirst = (first ?? "").Trim();
		return trimmedFirst.Length != 0 ? trimmedFirst : (second ?? "").Trim();
	}
}
