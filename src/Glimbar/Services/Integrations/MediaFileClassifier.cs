using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Glimbar.Services.Integrations;

internal static class MediaFileClassifier
{
	private static readonly string[] _videoExtensions = new string[10]
	{
		".mp4",
		".mov",
		".mkv",
		".avi",
		".webm",
		".m4v",
		".mxf",
		".mpg",
		".mpeg",
		".wmv"
	};

	private static readonly string[] _imageExtensions = new string[20]
	{
		".png",
		".jpg",
		".jpeg",
		".jfif",
		".jpe",
		".tif",
		".tiff",
		".psd",
		".dng",
		".webp",
		".heic",
		".gif",
		".bmp",
		".cr2",
		".cr3",
		".nef",
		".arw",
		".raf",
		".orf",
		".rw2"
	};

	public static bool IsMediaFile(string path)
	{
		return IsVideoFile(path) || IsImageFile(path);
	}

	private static bool IsVideoFile(string path)
	{
		return _videoExtensions.Any((string value) => path.EndsWith(value, StringComparison.OrdinalIgnoreCase));
	}

	private static bool IsImageFile(string path)
	{
		return _imageExtensions.Any((string value) => path.EndsWith(value, StringComparison.OrdinalIgnoreCase));
	}

	public static async Task<string> DescribeMediaFile(string path)
	{
		try
		{
			StorageFile storageFile = await StorageFile.GetFileFromPathAsync(path);
			string formattedSize = PartialFileMonitor.FormatBytes((long)(await storageFile.GetBasicPropertiesAsync()).Size);
			List<string> details = new List<string>();
			if (IsVideoFile(path))
			{
				VideoProperties videoProperties = await storageFile.Properties.GetVideoPropertiesAsync();
				if (videoProperties.Width != 0)
				{
					details.Add($"{videoProperties.Width}x{videoProperties.Height}");
				}
				if (videoProperties.Duration > TimeSpan.Zero)
				{
					details.Add(GrowingFileMonitor.FormatDuration(videoProperties.Duration.TotalSeconds));
				}
				if (videoProperties.Bitrate != 0)
				{
					details.Add($"{(double)videoProperties.Bitrate / 1000000.0:0.#} Mbps");
				}
			}
			else
			{
				ImageProperties imageProperties = await storageFile.Properties.GetImagePropertiesAsync();
				if (imageProperties.Width != 0)
				{
					details.Add($"{imageProperties.Width}x{imageProperties.Height}");
					double megapixels = (double)imageProperties.Width * (double)imageProperties.Height / 1000000.0;
					if (megapixels >= 1.0)
					{
						details.Add($"{megapixels:0.#} MP");
					}
				}
				if (!string.IsNullOrWhiteSpace(imageProperties.CameraModel))
				{
					details.Add(imageProperties.CameraModel.Trim());
				}
			}
			details.Add(formattedSize);
			return string.Join(", ", details);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Media info unavailable for " + path + ": " + exception.Message);
			return "";
		}
	}
}
