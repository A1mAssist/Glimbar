using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Glimbar.Services.Integrations;

internal sealed class ClipboardHistoryStore : IDisposable
{
	private readonly ClipboardWin32Bridge _bridge;

	private readonly ClipboardHistoryPersistence _persistence;

	private readonly List<ClipboardEntry> _entries = new List<ClipboardEntry>();

	private bool _suppressCapture;

	public int HistorySize { get; set; } = 12;

	public TimeSpan RetentionPeriod { get; set; } = TimeSpan.FromHours(10);

	private volatile bool _captureEnabled;

	public event Action? HistoryChanged;

	public event Action? ItemCopied;

	private string? _currentEntryKey;

	private Action<Action>? _uiInvoker;

	private int _captureInProgress;

	private int _pendingCapture;

	private int _captureGeneration = 1;

	private int _copyRequest;

	internal int CaptureGeneration => Volatile.Read(ref _captureGeneration);

	internal Action<string> WriteText { get; init; } = ClipboardWin32Bridge.WriteText;

	internal Action<IReadOnlyList<string>> WriteFiles { get; init; } = ClipboardWin32Bridge.SetClipboardFiles;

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

	public bool CaptureEnabled => _captureEnabled;

	public void SetCaptureEnabled(bool enabled)
	{
		if (_captureEnabled == enabled)
		{
			return;
		}
		_captureEnabled = enabled;
		Interlocked.Increment(ref _captureGeneration);
		if (!enabled)
		{
			Interlocked.Exchange(ref _pendingCapture, 0);
			_copyRequest++;
			CurrentEntryKey = null;
		}
	}

	public IReadOnlyList<ClipboardEntry> Entries => _entries;

	public ClipboardHistoryStore() : this(null) { }

	internal ClipboardHistoryStore(Action<Action>? invokeOnUi, string? storageDirectory = null)
	{
		_uiInvoker = invokeOnUi;
		string directory = storageDirectory ?? GlimbarAppDataPaths.RoamingDirectory;
		_bridge = new ClipboardWin32Bridge(Path.Combine(directory, "clipboard-images"));
		_persistence = new ClipboardHistoryPersistence(directory);
	}

	public void AttachWindow(OverlayWindow window, Action<Action> uiInvoker)
	{
		_uiInvoker = uiInvoker;
		_bridge.AttachWindow(window, OnClipboardUpdate);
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
		if (_captureEnabled && _bridge.IsCaptureCandidate())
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
					List<string>? files = _bridge.ReadClipboardFiles();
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
						string? clipboardText = _bridge.ReadClipboardText();
						if (clipboardText != null && _bridge.HasClipboardImage() && ClipboardCaptureFilter.ShouldPreferImageOverText(clipboardText))
						{
							ClipboardPicture? linkedPicture = _bridge.ReadClipboardPicture(out string _);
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
							ClipboardPicture? picture = _bridge.ReadClipboardPicture(out string skipReason);
							if (picture is not null)
							{
								AppLogger.Log("Clipboard: a picture copied");
								_uiInvoker?.Invoke(() =>
								{
									AddPictureEntry(picture, generation);
								});
							}
							else if (_bridge.HasClipboardImage())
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
		if (!CanCapture(generation) || !ClipboardHistoryPolicy.TryNormalizeText(text, out string normalized))
		{
			return false;
		}
		text = normalized;
		CurrentEntryKey = text;
		if (_entries.Any((ClipboardEntry entry) => entry.Pinned && entry.Text == text))
		{
			HistoryChanged?.Invoke();
			return true;
		}
		_entries.RemoveAll((ClipboardEntry entry) => entry.Text == text);
		_entries.Insert(CountPinnedEntries(), new ClipboardEntry(text, ClipboardHistoryPolicy.BuildPreview(text), DateTimeOffset.Now));
		TrimEntries();
		HistoryChanged?.Invoke();
		ItemCopied?.Invoke();
		ScheduleSave();
		return true;
	}

	private List<ClipboardHistoryPolicy.EntryState> SnapshotStates()
	{
		List<ClipboardHistoryPolicy.EntryState> states = new List<ClipboardHistoryPolicy.EntryState>(_entries.Count);
		for (int index = 0; index < _entries.Count; index++)
		{
			ClipboardEntry entry = _entries[index];
			states.Add(new ClipboardHistoryPolicy.EntryState(entry.Pinned, entry.At));
		}
		return states;
	}

	private int CountPinnedEntries()
	{
		return ClipboardHistoryPolicy.CountPinned(SnapshotStates());
	}

	private void TrimEntries()
	{
		IReadOnlyList<int> removals = ClipboardHistoryPolicy.GetTrimRemovals(SnapshotStates(), DateTimeOffset.Now, RetentionPeriod, HistorySize);
		int removedBefore = 0;
		foreach (int originalIndex in removals)
		{
			int currentIndex = originalIndex - removedBefore;
			ClipboardEntry removedEntry = _entries[currentIndex];
			_entries.RemoveAt(currentIndex);
			DeletePictureFile(removedEntry);
			removedBefore++;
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
				_entries.Insert(0, new ClipboardEntry(text, ClipboardHistoryPolicy.BuildPreview(text), dateTimeOffset));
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
				ClipboardWin32Bridge.SetClipboardImageFile(imagePath);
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
		ClipboardHistoryPolicy.PinToggle? toggle = ClipboardHistoryPolicy.PlanPinToggle(SnapshotStates(), entryIndex);
		if (toggle is not { } plan)
		{
			return;
		}
		ClipboardEntry entry = _entries[plan.SourceIndex];
		_entries.RemoveAt(plan.SourceIndex);
		ClipboardEntry movedEntry = plan.RefreshTimestamp
			? (entry with { Pinned = plan.Pinned, At = DateTimeOffset.Now })
			: (entry with { Pinned = plan.Pinned });
		_entries.Insert(plan.DestinationIndex, movedEntry);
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

	public void ClearAll()
	{
		if (_entries.Count == 0)
		{
			return;
		}
		List<ClipboardEntry> removedEntries = _entries.ToList();
		_entries.Clear();
		CurrentEntryKey = null;
		foreach (ClipboardEntry item in removedEntries)
		{
			DeletePictureFile(item);
		}
		HistoryChanged?.Invoke();
		ScheduleSave();
	}

	public void Load()
	{
		try
		{
			List<StoredClipboardEntry>? source = _persistence.Load();
			if (source is null)
			{
				return;
			}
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
					_entries.Add(new ClipboardEntry(item.Text, ClipboardHistoryPolicy.BuildPreview(item.Text), item.At, item.Pinned));
				}
			}
			IReadOnlyList<int> order = ClipboardHistoryPolicy.GetPinnedFirstOrder(SnapshotStates());
			List<ClipboardEntry> collection = new List<ClipboardEntry>(order.Count);
			foreach (int index in order)
			{
				collection.Add(_entries[index]);
			}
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
			_persistence.ScheduleSave(_entries.Select((ClipboardEntry entry) => new StoredClipboardEntry(entry.Text, entry.At, entry.Pinned, entry.ImagePath, entry.Width, entry.Height, entry.Files?.ToList(), entry.Folders?.ToList())).ToList());
		}
	}

	public void Dispose()
	{
		_copyRequest++;
		_captureEnabled = false;
		Interlocked.Exchange(ref _pendingCapture, 0);
		_bridge.RemoveListener();
		_persistence.Dispose();
	}
}
