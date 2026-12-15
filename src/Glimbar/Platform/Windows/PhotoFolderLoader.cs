using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using SkiaSharp;
using Glimbar.Services.Integrations;

namespace Glimbar.Platform.Windows;

internal sealed class PhotoFolderLoader : IDisposable
{
	private static readonly TimeSpan SlideInterval = TimeSpan.FromSeconds(30L);

	private const int MaxPictures = 400;

	private const int DecodeSize = 520;

	private static readonly HashSet<string> PictureExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		".jpg",
		".jpeg",
		".jfif",
		".jpe",
		".png",
		".webp",
		".bmp",
		".gif"
	};

	private readonly Action<Action> _post;

	private readonly Random _random = new Random();

	private string? _configuredFolder;

	private string _folder = "";

	private string[] _paths = Array.Empty<string>();

	private int _index;

	private DateTime _lastLoad = DateTime.MinValue;

	private int _loading;

	public string PhotoStatus { get; private set; } = "";

	private const FileAttributes RecallOnOpen = (FileAttributes)262144;

	private const FileAttributes RecallOnDataAccess = (FileAttributes)4194304;

	public SKImage? CurrentPhoto { get; private set; }
	public string? CurrentPhotoPath { get; private set; }

	public PhotoFolderLoader(Action<Action> post)
	{
		_post = post;
	}

	public void LoadNextPhotoIfDue(bool enabled, string configuredFolder)
	{
		if (!enabled)
		{
			return;
		}
		if (!string.Equals(configuredFolder, _configuredFolder, StringComparison.Ordinal))
		{
			_configuredFolder = configuredFolder;
			_folder = ((configuredFolder.Length > 0) ? configuredFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
			_paths = Array.Empty<string>();
			_lastLoad = DateTime.MinValue;
		}
		if (DateTime.UtcNow - _lastLoad < SlideInterval || Interlocked.Exchange(ref _loading, 1) == 1)
			return;

		_lastLoad = DateTime.UtcNow;
		string[] paths = _paths;
		string folder = _folder;
		_ = Task.Run(() => LoadNextPhoto(folder, paths));
	}

	private void LoadNextPhoto(string folder, string[] paths)
	{
		try
		{
			if (paths.Length == 0 || _index >= paths.Length)
				paths = LoadPaths(folder);
			if (paths.Length == 0)
			{
				string status = Directory.Exists(folder) ? GlimbarLocalization.Translate("No pictures in this folder")
					: GlimbarLocalization.Translate("Folder not found");
				_post(() =>
				{
					if (IsCurrentFolder(folder))
					{
						_paths = Array.Empty<string>();
						PhotoStatus = status;
					}
				});
				return;
			}

			SKImage? image = null;
			string path = "";
			for (int attempt = 0; attempt < 3 && image is null && _index < paths.Length; attempt++)
			{
				path = paths[_index++];
				image = DecodePhoto(path);
			}
			_post(() => PublishPhoto(folder, paths, path, image));
		}
		catch (Exception exception)
		{
			AppLogger.Log("Photos: " + exception.Message);
		}
		finally
		{
			Interlocked.Exchange(ref _loading, 0);
		}
	}

	private void PublishPhoto(string folder, string[] paths, string path, SKImage? image)
	{
		if (!IsCurrentFolder(folder))
		{
			image?.Dispose();
			return;
		}
		_paths = paths;
		if (image is null)
		{
			if (CurrentPhoto is null)
				PhotoStatus = GlimbarLocalization.Translate("Could not open the picture");
			return;
		}
		var previous = CurrentPhoto;
		CurrentPhoto = image;
		CurrentPhotoPath = path;
		previous?.Dispose();
		PhotoStatus = "";
	}

	private bool IsCurrentFolder(string folder) => string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase);

	private string[] LoadPaths(string folder)
	{
		if (!Directory.Exists(folder))
		{
			return Array.Empty<string>();
		}
		EnumerationOptions enumerationOptions = new EnumerationOptions
		{
			RecurseSubdirectories = true,
			IgnoreInaccessible = true,
			AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline |
				RecallOnOpen | RecallOnDataAccess
		};
		string[] array = (from path in Directory.EnumerateFiles(folder, "*", enumerationOptions)
						  where PictureExtensions.Contains(Path.GetExtension(path))
						  select path).Take(MaxPictures).ToArray();
		_random.Shuffle(array);
		_index = 0;
		return array;
	}

	private static SKImage? DecodePhoto(string path)
	{
		try
		{
			using var codec = SKCodec.Create(path);
			if (codec is null)
				return null;
			using var bitmap = ImageScaler.DecodeScaled(codec, DecodeSize);
			return bitmap is null ? null : ApplyOrientation(bitmap, codec.EncodedOrigin);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Photos: " + Path.GetFileName(path) + ": " + exception.Message);
			return null;
		}
	}

	internal static SKImage ApplyOrientation(SKBitmap bitmap, SKEncodedOrigin origin)
	{
		int degrees = origin switch
		{
			SKEncodedOrigin.RightTop => 90,
			SKEncodedOrigin.BottomRight => 180,
			SKEncodedOrigin.LeftBottom => 270,
			_ => 0,
		};
		if (degrees == 0)
			return SKImage.FromBitmap(bitmap);

		bool swapAxes = degrees != 180;
		var info = new SKImageInfo(swapAxes ? bitmap.Height : bitmap.Width,
			swapAxes ? bitmap.Width : bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var rotated = new SKBitmap(info);
		using (var canvas = new SKCanvas(rotated))
		{
			canvas.Translate(info.Width / 2f, info.Height / 2f);
			canvas.RotateDegrees(degrees);
			canvas.Translate(-bitmap.Width / 2f, -bitmap.Height / 2f);
			using var image = SKImage.FromBitmap(bitmap);
			canvas.DrawImage(image, 0f, 0f, new SKSamplingOptions(SKFilterMode.Nearest));
		}
		return SKImage.FromBitmap(rotated);
	}

	public void Dispose()
	{
		CurrentPhoto?.Dispose();
		CurrentPhoto = null;
	}
}
