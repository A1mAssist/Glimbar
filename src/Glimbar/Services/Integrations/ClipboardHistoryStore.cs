using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Windowing;
using SkiaSharp;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal sealed class ClipboardHistoryStore : IDisposable
{
	public sealed record ClipboardPicture
	{
		public string Key { get; set; }

		public string Path { get; set; }

		public int Width { get; set; }

		public int Height { get; set; }

		public ClipboardPicture(string key, string path, int width, int height)
		{
			this.Key = key;
			this.Path = path;
			this.Width = width;
			this.Height = height;
		}

		public void Deconstruct(out string key, out string path, out int width, out int height)
		{
			key = Key;
			path = Path;
			width = Width;
			height = Height;
		}
	}

	public sealed record StoredClipboardEntry(string Text, DateTimeOffset timestamp, bool Pinned, string? ImagePath = null, int Width = 0, int Height = 0, List<string>? Files = null, List<string>? Folders = null)
	{
		public string Text { get; set; } = Text;

		public DateTimeOffset At { get; set; } = timestamp;

		public bool Pinned { get; set; } = Pinned;

		public string? ImagePath { get; set; } = ImagePath;

		public int Width { get; set; } = Width;

		public int Height { get; set; } = Height;

		public List<string>? Files { get; set; } = Files;

		public List<string>? Folders { get; set; } = Folders;

		public override string ToString()
		{
			StringBuilder stringBuilder = new StringBuilder();
			stringBuilder.Append("Stored");
			stringBuilder.Append(" { ");
			if (PrintMembers(stringBuilder))
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append('}');
			return stringBuilder.ToString();
		}

		private bool PrintMembers(StringBuilder builder)
		{
			RuntimeHelpers.EnsureSufficientExecutionStack();
			builder.Append("Text = ");
			builder.Append((object?)Text);
			builder.Append(", At = ");
			builder.Append(At.ToString());
			builder.Append(", Pinned = ");
			builder.Append(Pinned.ToString());
			builder.Append(", ImagePath = ");
			builder.Append((object?)ImagePath);
			builder.Append(", Width = ");
			builder.Append(Width.ToString());
			builder.Append(", Height = ");
			builder.Append(Height.ToString());
			builder.Append(", Files = ");
			builder.Append(Files);
			builder.Append(", Folders = ");
			builder.Append(Folders);
			return true;
		}
	}

	private const int _maxTextLength = 20000;

	private const int _previewLength = 80;

	private const int _maxEntries = 50;

	private static readonly TimeSpan _saveDelay = TimeSpan.FromSeconds(1L);

	private static readonly string[] ExcludedFormatNames = new string[2]
	{
		"ExcludeClipboardContentFromMonitorProcessing",
		"Clipboard Viewer Ignore"
	};

	private readonly uint _clipboardViewerFormat = Win32NativeApi.RegisterClipboardFormat("CanIncludeInClipboardHistory");

	private const int _maxImageBytes = 60000000;

	private const string _imagePrefix = "\u0001image:";

	private readonly uint _imageFormat = Win32NativeApi.RegisterClipboardFormat("PNG");

	private readonly uint _pngFormat = Win32NativeApi.RegisterClipboardFormat("image/png");

	private readonly List<ClipboardEntry> _entries = new List<ClipboardEntry>();

	private readonly uint[] _excludedFormats;

	private readonly Timer _saveTimer;

	private readonly object _saveLock = new object();

	private IReadOnlyList<StoredClipboardEntry>? _pendingSave;

	private nint _windowHandle;

	private bool _suppressCapture;

	public int HistorySize { get; set; } = 12;

	public TimeSpan RetentionPeriod { get; set; } = TimeSpan.FromHours(10);

	private volatile bool _captureEnabled = true;

	public event Action? HistoryChanged;

	public event Action? ItemCopied;

	private string? _currentEntryKey;

	private Action<Action>? _uiInvoker;

	private int _captureInProgress;

	private int _pendingCapture;
	private int _captureGeneration = 1;
	private int _copyRequest;
	internal int CaptureGeneration => Volatile.Read(ref _captureGeneration);
	internal Action<string> WriteText { get; init; } = Clipboard.SetText;
	internal Action<IReadOnlyList<string>> WriteFiles { get; init; } = SetClipboardFiles;

	private const int MaxClipboardOpenAttempts = 10;

	private const int _clipboardRetryDelayMs = 15;

	private const string _filesPrefix = "\u0001files:";

	private const int BitmapFileHeaderSize = 14;

	private bool _demoMode;

	public string? CurrentEntryKey
	{
		get
		{
			return _currentEntryKey;
		}
		private set
		{
			_currentEntryKey = value;
		}
	}

	private static ReadOnlySpan<byte> PngSignature => new byte[8] { 137, 80, 78, 71, 13, 10, 26, 10 };

	private static ReadOnlySpan<byte> PngEndChunk => "IEND"u8;

	private readonly string _storageDirectory;
	private string GetHistoryFilePath() => Path.Combine(_storageDirectory, "clipboard.dat");
	private string GetImageDirectory() => Path.Combine(_storageDirectory, "clipboard-images");

	public bool CaptureEnabled => _captureEnabled;

	public void SetCaptureEnabled(bool enabled)
	{
		if (_captureEnabled == enabled)
		{
			return;
		}
		_captureEnabled = enabled;
		int generation = Interlocked.Increment(ref _captureGeneration);
		if (!enabled)
		{
			Interlocked.Exchange(ref _pendingCapture, 0);
			_copyRequest++;
			CurrentEntryKey = null;
			_entries.Clear();
			HistoryChanged?.Invoke();
			ScheduleSave();
			if (!_demoMode)
			{
				Task.Run(() => DeleteOrphanPictures(generation));
			}
		}
	}

	private void DeleteOrphanPictures(int generation)
	{
		try
		{
			if (!Directory.Exists(GetImageDirectory()))
			{
				return;
			}
			foreach (string picturePath in Directory.EnumerateFiles(GetImageDirectory(), "*.png"))
			{
				if (_captureEnabled || generation != CaptureGeneration)
				{
					break;
				}
				try
				{
					File.Delete(picturePath);
				}
				catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
				{
					AppLogger.Log("Clipboard picture not deleted: " + exception.Message);
				}
			}
		}
		catch (Exception cleanupError) when (cleanupError is IOException || cleanupError is UnauthorizedAccessException)
		{
			AppLogger.Log("Clipboard pictures not deleted: " + cleanupError.Message);
		}
	}

	public IReadOnlyList<ClipboardEntry> Entries => _entries;

	public ClipboardHistoryStore() : this(null) { }

	internal ClipboardHistoryStore(Action<Action>? invokeOnUi, string? storageDirectory = null)
	{
		_uiInvoker = invokeOnUi;
		_storageDirectory = storageDirectory ?? GlimbarAppDataPaths.RoamingDirectory;
		_excludedFormats = ExcludedFormatNames.Select(Win32NativeApi.RegisterClipboardFormat).ToArray();
		_saveTimer = new Timer(delegate
		{
			Save();
		}, null, -1, -1);
	}

	public void AttachWindow(OverlayWindow window, Action<Action> uiInvoker)
	{
		_uiInvoker = uiInvoker;
		_windowHandle = window.Handle;
		window.ClipboardUpdated += OnClipboardUpdate;
		if (!Win32NativeApi.AddClipboardFormatListener(_windowHandle))
		{
			AppLogger.Log("AddClipboardFormatListener failed");
		}
	}

	private void OnClipboardUpdate()
	{
		if (_suppressCapture)
		{
			_suppressCapture = false;
			return;
		}
		_copyRequest++;
		if (CurrentEntryKey != null)
		{
			CurrentEntryKey = null;
			HistoryChanged?.Invoke();
		}
		if (_captureEnabled && (Win32NativeApi.IsClipboardFormatAvailable(13u) || HasClipboardImage() || Win32NativeApi.IsClipboardFormatAvailable(15u)) && !_excludedFormats.Any((uint clipboardFormat) => clipboardFormat != 0 && Win32NativeApi.IsClipboardFormatAvailable(clipboardFormat)))
		{
			Interlocked.Exchange(ref _pendingCapture, CaptureGeneration);
			ProcessClipboard();
		}
	}

	private void ProcessClipboard()
	{
		if (Interlocked.CompareExchange(ref _captureInProgress, 1, 0) != 0)
		{
			return;
		}
		Task.Run(() =>
		{
			try
			{
				while (true)
				{
					int generation = Interlocked.Exchange(ref _pendingCapture, 0);
					if (generation == 0) break;
					if (!CanCapture(generation)) continue;
					List<string>? files = ReadClipboardFiles();
					if (files != null)
					{
						List<string> directories = files.Where(Directory.Exists).ToList();
						AppLogger.Log($"Clipboard: {files.Count} file(s) copied");
						_uiInvoker?.Invoke(() =>
						{
							AddFilesEntry(files, directories, generation);
						});
					}
					else
					{
						string? clipboardText = ReadClipboardText(_excludedFormats, _clipboardViewerFormat);
						if (clipboardText != null && HasClipboardImage() && ClipboardCaptureFilter.ShouldPreferImageOverText(clipboardText))
						{
							ClipboardPicture? linkedPicture = ReadClipboardPicture(out string _);
							if (linkedPicture is not null)
							{
								Action<Action>? invokeOnUi = _uiInvoker;
								if (invokeOnUi != null)
								{
									AppLogger.Log("Clipboard: a picture copied with its address");
									invokeOnUi(() =>
									{
										AddPictureEntry(linkedPicture, generation);
									});
									continue;
								}
							}
						}
						if (clipboardText != null)
						{
							_uiInvoker?.Invoke(() =>
							{
								AddTextEntry(clipboardText, generation);
							});
						}
						else
						{
							ClipboardPicture? picture = ReadClipboardPicture(out string skipReason);
							if (picture is not null)
							{
								AppLogger.Log("Clipboard: a picture copied");
								_uiInvoker?.Invoke(() =>
								{
									AddPictureEntry(picture, generation);
								});
							}
							else if (HasClipboardImage())
							{
								AppLogger.Log("Clipboard: a picture was copied but not kept: " + skipReason);
							}
						}
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Clipboard read failed: " + exception.Message);
			}
			finally
			{
				Interlocked.Exchange(ref _captureInProgress, 0);
				if (Volatile.Read(ref _pendingCapture) != 0)
				{
					ProcessClipboard();
				}
			}
		});
	}

	private static string? ReadClipboardText(uint[] excludedFormats, uint clipboardViewerFormat)
	{
		bool clipboardOpened = false;
		for (int index = 0; index < 10; index++)
		{
			if (clipboardOpened = Win32NativeApi.OpenClipboard(0))
			{
				break;
			}
			Thread.Sleep(15);
		}
		if (!clipboardOpened)
		{
			return null;
		}
		try
		{
			if (IsExcludedFormat(excludedFormats, clipboardViewerFormat))
			{
				return null;
			}
			nint textHandle = Win32NativeApi.GetClipboardData(13u);
			if (textHandle == 0)
			{
				return null;
			}
			nint textPointer = Win32NativeApi.GlobalLock(textHandle);
			if (textPointer == 0)
			{
				return null;
			}
			try
			{
				int characterCount = (int)Math.Min((long)(Win32NativeApi.GlobalSize(textHandle) / 2), _maxTextLength + 1L);
				string text = Marshal.PtrToStringUni(textPointer, characterCount);
				int terminatorIndex = text.IndexOf('\0');
				return (terminatorIndex >= 0) ? text.Substring(0, terminatorIndex) : text;
			}
			finally
			{
				Win32NativeApi.GlobalUnlock(textHandle);
			}
		}
		finally
		{
			Win32NativeApi.CloseClipboard();
		}
	}

	private static bool IsExcludedFormat(uint[] excludedFormats, uint clipboardViewerFormat)
	{
		if (excludedFormats.Any(formatId => formatId != 0 && Win32NativeApi.IsClipboardFormatAvailable(formatId)))
		{
			return true;
		}
		if (clipboardViewerFormat == 0 || !Win32NativeApi.IsClipboardFormatAvailable(clipboardViewerFormat))
		{
			return false;
		}
		nint dataHandle = Win32NativeApi.GetClipboardData(clipboardViewerFormat);
		if (dataHandle == 0 || (long)Win32NativeApi.GlobalSize(dataHandle) < 4L)
		{
			return false;
		}
		nint dataPointer = Win32NativeApi.GlobalLock(dataHandle);
		if (dataPointer == 0)
		{
			return false;
		}
		try
		{
			return Marshal.ReadInt32(dataPointer) == 0;
		}
		finally
		{
			Win32NativeApi.GlobalUnlock(dataHandle);
		}
	}

	private List<string>? ReadClipboardFiles()
	{
		if (!Win32NativeApi.IsClipboardFormatAvailable(15u))
		{
			return null;
		}
		bool clipboardOpened = false;
		for (int index = 0; index < 10; index++)
		{
			if (clipboardOpened = Win32NativeApi.OpenClipboard(0))
			{
				break;
			}
			Thread.Sleep(15);
		}
		if (!clipboardOpened)
		{
			return null;
		}
		try
		{
			if (IsExcludedFormat(_excludedFormats, _clipboardViewerFormat))
			{
				return null;
			}
			nint dropHandle = Win32NativeApi.GetClipboardData(15u);
			if (dropHandle == 0)
			{
				return null;
			}
			uint fileCount = Math.Min(Win32NativeApi.DragQueryFile(dropHandle, uint.MaxValue, null, 0u), 50u);
			List<string> files = new List<string>();
			for (uint fileIndex = 0u; fileIndex < fileCount; fileIndex++)
			{
				uint pathLength = Win32NativeApi.DragQueryFile(dropHandle, fileIndex, null, 0u);
				if (pathLength != 0)
				{
					char[] pathBuffer = new char[pathLength + 1];
					if (Win32NativeApi.DragQueryFile(dropHandle, fileIndex, pathBuffer, pathLength + 1) != 0)
					{
						files.Add(new string(pathBuffer, 0, (int)pathLength));
					}
				}
			}
			return (files.Count > 0) ? files : null;
		}
		finally
		{
			Win32NativeApi.CloseClipboard();
		}
	}

	private bool CanCapture(int generation) => _captureEnabled && generation == CaptureGeneration;

	internal void AddFilesEntry(List<string> files, List<string> directories, int generation)
	{
		if (!CanCapture(generation)) return;
		string entryKey = "\u0001files:" + string.Join("|", files);
		CurrentEntryKey = entryKey;
		if (_entries.Any((ClipboardEntry entry) => entry.Pinned && entry.Text == entryKey))
		{
			HistoryChanged?.Invoke();
			return;
		}
		_entries.RemoveAll((ClipboardEntry entry) => entry.Text == entryKey);
		_entries.Insert(CountPinnedEntries(), new ClipboardEntry(entryKey, DescribeFiles(files), DateTimeOffset.Now, false, null, 0, 0, files, directories));
		TrimEntries();
		HistoryChanged?.Invoke();
		ItemCopied?.Invoke();
		ScheduleSave();
	}

	private static string DescribeFiles(IReadOnlyList<string> files)
	{
		if (files.Count != 1)
		{
			return $"{files.Count} files";
		}
		return Path.GetFileName(files[0].TrimEnd('\\'));
	}

	private static void SetClipboardFiles(IReadOnlyList<string> files)
	{
		StringCollection stringCollection = new StringCollection();
		foreach (string item in files)
		{
			stringCollection.Add(item);
		}
		DataObject dataObject = new DataObject();
		dataObject.SetFileDropList(stringCollection);
		dataObject.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)));
		Clipboard.SetDataObject(dataObject, copy: true);
	}

	private bool HasClipboardImage()
	{
		if (!Win32NativeApi.IsClipboardFormatAvailable(17u) && !Win32NativeApi.IsClipboardFormatAvailable(8u))
		{
			return GetClipboardImageFormat() != 0;
		}
		return true;
	}

	private uint GetClipboardImageFormat()
	{
		if (_imageFormat == 0 || !Win32NativeApi.IsClipboardFormatAvailable(_imageFormat))
		{
			if (_pngFormat == 0 || !Win32NativeApi.IsClipboardFormatAvailable(_pngFormat))
			{
				return 0u;
			}
			return _pngFormat;
		}
		return _imageFormat;
	}

	private ClipboardPicture? ReadClipboardPicture(out string reason)
	{
		reason = "";
		byte[]? png = null;
		byte[]? bitmapBytes = null;
		int width = 0;
		int height = 0;
		bool opened = false;
		for (int index = 0; index < 10; index++)
		{
			if (opened = Win32NativeApi.OpenClipboard(0))
			{
				break;
			}
			Thread.Sleep(15);
		}
		if (!opened)
		{
			reason = "another program held the clipboard";
			return null;
		}
		try
		{
			if (IsExcludedFormat(_excludedFormats, _clipboardViewerFormat))
			{
				reason = "its app marked it as not for the clipboard history";
				return null;
			}
			uint format = GetClipboardImageFormat();
			if (format != 0 && ReadClipboardBytes(format) is { } candidate && TryReadPngSize(candidate) is { } size)
			{
				png = candidate;
				(width, height) = size;
			}
			else
			{
				bitmapBytes = ReadClipboardBytes(Win32NativeApi.IsClipboardFormatAvailable(17u) ? 17u : 8u, 14);
			}
		}
		finally
		{
			Win32NativeApi.CloseClipboard();
		}
		try
		{
			if (png is null)
			{
				if (bitmapBytes is null)
				{
					reason = "its app handed no picture over";
					return null;
				}
				using SKBitmap? bitmap = DecodeBitmap(bitmapBytes);
				if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
				{
					reason = "not a bitmap Glimbar can read";
					return null;
				}
				width = bitmap.Width;
				height = bitmap.Height;
				png = EncodePng(bitmap);
				if (png is null)
				{
					reason = "it could not be made into a PNG";
					return null;
				}
			}
			string imageId = Convert.ToHexString(SHA256.HashData(png)).Substring(0, 20).ToLowerInvariant();
			Directory.CreateDirectory(GetImageDirectory());
			string imagePath = Path.Combine(GetImageDirectory(), imageId + ".png");
			if (!File.Exists(imagePath))
			{
				File.WriteAllBytes(imagePath, png);
			}
			return new ClipboardPicture(_imagePrefix + imageId, imagePath, width, height);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
		{
			reason = exception.Message;
			return null;
		}
	}

	private static byte[]? ReadClipboardBytes(uint format, int offset = 0)
	{
		nint dataHandle = Win32NativeApi.GetClipboardData(format);
		if (dataHandle == 0)
		{
			return null;
		}
		long byteCount = (long)Win32NativeApi.GlobalSize(dataHandle);
		if (byteCount <= 0 || byteCount > 60000000)
		{
			return null;
		}
		nint dataPointer = Win32NativeApi.GlobalLock(dataHandle);
		if (dataPointer == 0)
		{
			return null;
		}
		try
		{
			byte[] buffer = new byte[offset + byteCount];
			Marshal.Copy(dataPointer, buffer, offset, (int)byteCount);
			return buffer;
		}
		finally
		{
			Win32NativeApi.GlobalUnlock(dataHandle);
		}
	}

	private static (int Width, int Height)? TryReadPngSize(byte[] png)
	{
		if (png.Length < 45 || !((ReadOnlySpan<byte>)png.AsSpan(0, 8)).SequenceEqual(PngSignature) || !((ReadOnlySpan<byte>)png.AsSpan(12, 4)).SequenceEqual("IHDR"u8))
		{
			return null;
		}
		int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
		int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
		if (width <= 0 || height <= 0)
		{
			return null;
		}
		if (((ReadOnlySpan<byte>)png.AsSpan(Math.Max(0, png.Length - 64))).IndexOf(PngEndChunk) < 0)
		{
			return null;
		}
		return (width, height);
	}

	private static SKBitmap? DecodeBitmap(byte[] bytes)
	{
		Span<byte> dib = bytes.AsSpan(14);
		if (dib.Length < 40)
		{
			return null;
		}
		int headerSize = BitConverter.ToInt32(dib);
		short bitsPerPixel = BitConverter.ToInt16(dib.Slice(14));
		int compression = BitConverter.ToInt32(dib.Slice(16));
		int colorsUsed = BitConverter.ToInt32(dib.Slice(32));
		int maskBytes = compression == 3 && headerSize == 40 ? 12 : 0;
		int paletteBytes = (bitsPerPixel <= 8 && colorsUsed == 0 ? 1 << bitsPerPixel : colorsUsed) * 4;
		int pixelOffset = 14 + headerSize + maskBytes + paletteBytes;
		bytes[0] = 66;
		bytes[1] = 77;
		BitConverter.TryWriteBytes(bytes.AsSpan(2), bytes.Length);
		BitConverter.TryWriteBytes(bytes.AsSpan(10), pixelOffset);
		return SKBitmap.Decode(bytes);
	}

	private static byte[]? EncodePng(SKBitmap bitmap)
	{
		using SKData encodedPng = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		return encodedPng?.ToArray();
	}

	internal void AddPictureEntry(ClipboardPicture picture, int generation)
	{
		if (!CanCapture(generation))
		{
			DeletePictureFile(new ClipboardEntry(picture.Key, "", DateTimeOffset.Now, false, picture.Path));
			return;
		}
		CurrentEntryKey = picture.Key;
		if (_entries.Any((ClipboardEntry entry) => entry.Pinned && entry.Text == picture.Key))
		{
			HistoryChanged?.Invoke();
			return;
		}
		_entries.RemoveAll((ClipboardEntry entry) => entry.Text == picture.Key);
		_entries.Insert(CountPinnedEntries(), new ClipboardEntry(picture.Key, $"Image {picture.Width} × {picture.Height}", DateTimeOffset.Now, false, picture.Path, picture.Width, picture.Height));
		TrimEntries();
		HistoryChanged?.Invoke();
		ItemCopied?.Invoke();
		ScheduleSave();
	}

	private void DeletePictureFile(ClipboardEntry entry)
	{
		string? imagePath = entry.ImagePath;
		if (imagePath == null || _entries.Any((ClipboardEntry otherEntry) => otherEntry.ImagePath == imagePath))
		{
			return;
		}
		try
		{
			if (File.Exists(imagePath))
			{
				File.Delete(imagePath);
			}
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Clipboard picture not deleted: " + exception.Message);
		}
	}

	internal bool AddTextEntry(string text, int generation)
	{
		if (!CanCapture(generation) || string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		if (text.Length > _maxTextLength)
		{
			int length = char.IsSurrogatePair(text, _maxTextLength - 1) ? _maxTextLength - 1 : _maxTextLength;
			text = text[..length];
		}
		CurrentEntryKey = text;
		if (_entries.Any((ClipboardEntry entry) => entry.Pinned && entry.Text == text))
		{
			HistoryChanged?.Invoke();
			return true;
		}
		_entries.RemoveAll((ClipboardEntry entry) => entry.Text == text);
		_entries.Insert(CountPinnedEntries(), new ClipboardEntry(text, MakePreview(text), DateTimeOffset.Now));
		TrimEntries();
		HistoryChanged?.Invoke();
		ItemCopied?.Invoke();
		ScheduleSave();
		return true;
	}

	private int CountPinnedEntries()
	{
		return Enumerable.Count(_entries, (ClipboardEntry entry) => entry.Pinned);
	}

	private void TrimEntries()
	{
		DateTimeOffset cutoff = DateTimeOffset.Now - RetentionPeriod;
		int unpinnedCount = 0;
		for (int index = 0; index < _entries.Count; index++)
		{
			if (!_entries[index].Pinned && (_entries[index].At < cutoff || ++unpinnedCount > HistorySize))
			{
				ClipboardEntry removedEntry = _entries[index];
				_entries.RemoveAt(index);
				index--;
				DeletePictureFile(removedEntry);
			}
		}
	}

	public void PruneHistory()
	{
		int count = _entries.Count;
		TrimEntries();
		if (_entries.Count != count)
		{
			HistoryChanged?.Invoke();
			ScheduleSave();
		}
	}

	public bool TryCopyText(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		_copyRequest++;
		int generation = CaptureGeneration;
		try
		{
			_suppressCapture = true;
			WriteText(text);
		}
		catch (Exception exception)
		{
			_suppressCapture = false;
			AppLogger.Log("Clipboard write failed: " + exception.Message);
			return false;
		}
		AddTextEntry(text, generation);
		return true;
	}

	public void SeedTexts(params string[] texts)
	{
		_demoMode = true;
		DateTimeOffset dateTimeOffset = DateTimeOffset.Now;
		foreach (string text in texts)
		{
			if (!string.IsNullOrWhiteSpace(text))
			{
				_entries.Insert(0, new ClipboardEntry(text, MakePreview(text), dateTimeOffset));
				dateTimeOffset = dateTimeOffset.AddSeconds(-40.0);
			}
		}
		while (_entries.Count > HistorySize)
		{
			_entries.RemoveAt(_entries.Count - 1);
		}
		HistoryChanged?.Invoke();
	}

	public void SeedImage(string imagePath, int width, int height)
	{
		_demoMode = true;
		_entries.Insert(0, new ClipboardEntry("\u0001image:demo", $"Image {width} × {height}", DateTimeOffset.Now.AddSeconds(-20.0), false, imagePath, width, height));
		HistoryChanged?.Invoke();
	}

	public void SeedFiles(params string[] paths)
	{
		_demoMode = true;
		_entries.Insert(0, new ClipboardEntry("\u0001files:" + string.Join("|", paths), DescribeFiles((IReadOnlyList<string>)paths), DateTimeOffset.Now.AddSeconds(-10.0), false, null, 0, 0, paths));
		HistoryChanged?.Invoke();
	}

	public void CopyEntry(int index, Action<bool> completed)
	{
		int request = ++_copyRequest;
		if (index < 0 || index >= _entries.Count)
		{
			completed(false);
			return;
		}
		ClipboardEntry entry = _entries[index];
		if (entry.Files is not { Count: > 0 } files)
		{
			completed(TryWriteEntry(entry, null));
			return;
		}

		void Commit(List<string> existing)
		{
			// A newer copy, an external clipboard change or disabling history supersedes this request.
			if (request != _copyRequest) return;
			int current = _entries.IndexOf(entry);
			if (current < 0) return;
			if (existing.Count == 0)
			{
				if (CurrentEntryKey == entry.Text) CurrentEntryKey = null;
				RemoveEntry(current);
				completed(false);
				return;
			}
			completed(TryWriteEntry(entry, existing));
		}

		List<string> ExistingFiles() => files.Where(path => File.Exists(path) || Directory.Exists(path)).ToList();
		if (_uiInvoker is not { } invokeOnUi)
			Commit(ExistingFiles());
		else
			_ = Task.Run(() =>
			{
				var existing = ExistingFiles();
				invokeOnUi(() => Commit(existing));
			});
	}

	private bool TryWriteEntry(ClipboardEntry entry, IReadOnlyList<string>? files)
	{
		try
		{
			_suppressCapture = true;
			if (entry.ImagePath is { } imagePath)
				SetClipboardImageFile(imagePath);
			else if (files != null)
				WriteFiles(files);
			else
				WriteText(entry.Text);
		}
		catch (Exception exception)
		{
			_suppressCapture = false;
			AppLogger.Log("Clipboard write failed: " + exception.Message);
			return false;
		}
		CurrentEntryKey = entry.Text;
		HistoryChanged?.Invoke();
		return true;
	}

	private static void SetClipboardImageFile(string path)
	{
		byte[] buffer = File.ReadAllBytes(path);
		BitmapImage bitmapImage = new BitmapImage();
		bitmapImage.BeginInit();
		bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
		bitmapImage.StreamSource = new MemoryStream(buffer);
		bitmapImage.EndInit();
		bitmapImage.Freeze();
		DataObject dataObject = new DataObject();
		dataObject.SetImage(bitmapImage);
		dataObject.SetData("PNG", new MemoryStream(buffer));
		Clipboard.SetDataObject(dataObject, copy: true);
	}

	public static async Task<string?> OcrImageAsync(string path)
	{
		try
		{
			OcrEngine ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages();
			if (ocrEngine is null)
			{
				return null;
			}
			using IRandomAccessStream stream = await (await StorageFile.GetFileFromPathAsync(path)).OpenAsync(FileAccessMode.Read);
			using SoftwareBitmap bitmap = await (await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream)).GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
			OcrResult ocrResult = await ocrEngine.RecognizeAsync(bitmap);
			string text = string.Join(Environment.NewLine, ocrResult.Lines.Select((OcrLine ocrLine) => ocrLine.Text)).Trim();
			return (text.Length > 0) ? text : null;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Text from picture failed: " + exception.Message);
			return null;
		}
	}

	public void TogglePin(int entryIndex)
	{
		if (entryIndex < 0 || entryIndex >= _entries.Count)
		{
			return;
		}
		ClipboardEntry entry = _entries[entryIndex];
		_entries.RemoveAt(entryIndex);
		if (entry.Pinned)
		{
			_entries.Insert(CountPinnedEntries(), entry with { Pinned = false, At = DateTimeOffset.Now });
		}
		else
		{
			if (CountPinnedEntries() >= 50)
			{
				_entries.Insert(entryIndex, entry);
				return;
			}
			_entries.Insert(0, entry with { Pinned = true });
		}
		TrimEntries();
		HistoryChanged?.Invoke();
		ScheduleSave();
	}

	public void RemoveEntry(int index)
	{
		if (index >= 0 && index < _entries.Count)
		{
			ClipboardEntry removedEntry = _entries[index];
			_entries.RemoveAt(index);
			DeletePictureFile(removedEntry);
			HistoryChanged?.Invoke();
			ScheduleSave();
		}
	}

	public void ClearUnpinned()
	{
		List<ClipboardEntry> list = _entries.Where((ClipboardEntry entry) => !entry.Pinned).ToList();
		_entries.RemoveAll((ClipboardEntry entry) => !entry.Pinned);
		foreach (ClipboardEntry item in list)
		{
			DeletePictureFile(item);
		}
		HistoryChanged?.Invoke();
		ScheduleSave();
	}

	public void Load()
	{
		if (!_captureEnabled) return;
		try
		{
			if (!File.Exists(GetHistoryFilePath()))
			{
				return;
			}
			string text = DpapiStringProtector.Unprotect(File.ReadAllText(GetHistoryFilePath()));
			if (text.Length == 0)
			{
				return;
			}
			List<StoredClipboardEntry>? source = JsonSerializer.Deserialize<List<StoredClipboardEntry>>(text) ?? new List<StoredClipboardEntry>();
			_entries.Clear();
			foreach (StoredClipboardEntry item in source.Where((StoredClipboardEntry entry) => !string.IsNullOrWhiteSpace(entry.Text)))
			{
				List<string>? files = item.Files;
				if (files != null && files.Count > 0)
				{
					_entries.Add(new ClipboardEntry(item.Text, DescribeFiles(files), item.At, item.Pinned, null, 0, 0, files, item.Folders));
					continue;
				}
				string? imagePath = item.ImagePath;
				if (imagePath != null)
				{
					if (File.Exists(imagePath))
					{
						_entries.Add(new ClipboardEntry(item.Text, $"Image {item.Width} × {item.Height}", item.At, item.Pinned, imagePath, item.Width, item.Height));
					}
				}
				else
				{
					_entries.Add(new ClipboardEntry(item.Text, MakePreview(item.Text), item.At, item.Pinned));
				}
			}
			List<ClipboardEntry> collection = _entries.OrderByDescending((ClipboardEntry entry) => entry.Pinned).ToList();
			_entries.Clear();
			_entries.AddRange(collection);
			TrimEntries();
			HistoryChanged?.Invoke();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Saved clipboard not read: " + exception.Message);
		}
	}

	private void ScheduleSave()
	{
		if (!_demoMode)
		{
			Interlocked.Exchange(ref _pendingSave, _entries.Select((ClipboardEntry entry) => new StoredClipboardEntry(entry.Text, entry.At, entry.Pinned, entry.ImagePath, entry.Width, entry.Height, entry.Files?.ToList(), entry.Folders?.ToList())).ToList());
			_saveTimer.Change(_saveDelay, Timeout.InfiniteTimeSpan);
		}
	}

	private void Save()
	{
		lock (_saveLock)
		{
			var readOnlyList = Interlocked.Exchange(ref _pendingSave, null);
			if (readOnlyList == null) return;
			try
			{
				if (readOnlyList.Count == 0)
				{
					if (File.Exists(GetHistoryFilePath()))
					{
						File.Delete(GetHistoryFilePath());
					}
				}
				else
				{
					string text = GetHistoryFilePath() + ".tmp";
					File.WriteAllText(text, DpapiStringProtector.Protect(JsonSerializer.Serialize(readOnlyList)));
					File.Move(text, GetHistoryFilePath(), overwrite: true);
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Clipboard not saved: " + exception.Message);
			}
		}
	}

	private static string MakePreview(string rawText)
	{
		string previewText = rawText.Replace("\r", " ").Replace("\n", " ").Replace('\t', ' ')
			.Trim();
		while (previewText.Contains("  "))
		{
			previewText = previewText.Replace("  ", " ");
		}
		if (previewText.Length <= 80)
		{
			return previewText;
		}
		return previewText.Substring(0, 80);
	}

	public void Dispose()
	{
		_copyRequest++;
		_captureEnabled = false;
		Interlocked.Exchange(ref _pendingCapture, 0);
		if (_windowHandle != 0)
		{
			Win32NativeApi.RemoveClipboardFormatListener(_windowHandle);
		}
		_saveTimer.Dispose();
		Save();
	}
}
