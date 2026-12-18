using System;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using static Glimbar.Core.Clipboard.CaptureRecorderState;

namespace Glimbar.Platform.Graphics;

internal sealed class CardRecorderService : IDisposable
{
	private sealed class CardRecorderKeyHook : IDisposable
	{
		private delegate nint LowLevelKeyboardProc(int hookCode, nint wParam, nint lParam);

		private struct CardRecorderHookMessage
		{
			public nint Window;

			public uint Id;

			public nint WParam;

			public nint LParam;

			public uint Time;

			public int X;

			public int Y;
		}

		private const int LowLevelKeyboard = 13;

		private const int KeyDown = 256;

		private const int SystemKeyDown = 260;

		private const int Quit = 18;

		private const int ShiftKey = 16;

		private const int ControlKey = 17;

		private const int AltKey = 18;

		private readonly CardRecorderService _recorder;

		private readonly LowLevelKeyboardProc _keyboardProc;

		private uint _hookThreadId;

		public CardRecorderKeyHook(CardRecorderService recorder)
		{
			_recorder = recorder;
			_keyboardProc = OnKeyboardEvent;
			Thread thread = new Thread(RunHookMessageLoop);
			thread.IsBackground = true;
			thread.Name = "Card recorder keys";
			thread.Start();
		}

		private void RunHookMessageLoop()
		{
			_hookThreadId = GetCurrentThreadId();
			nint hook = SetWindowsHookExW(13, _keyboardProc, GetModuleHandleW(null), 0u);
			if (hook == 0)
			{
				AppLogger.Log($"Card recorder: its shortcuts cannot be watched ({Marshal.GetLastWin32Error()})");
			}
			else
			{
				while (GetMessageW(out _, 0, 0u, 0u) > 0)
				{
				}
				UnhookWindowsHookEx(hook);
			}
		}

		private nint OnKeyboardEvent(int hookCode, nint wParam, nint lParam)
		{
			if (hookCode >= 0 && wParam is 256 or 260)
			{
				try
				{
					int virtualKey = Marshal.ReadInt32(lParam);
					bool shiftDown = GetAsyncKeyState(16) < 0;
					bool controlDown = GetAsyncKeyState(17) < 0;
					bool altDown = GetAsyncKeyState(18) < 0;
					foreach (CaptureShortcut shortcut in _recorder._shareSettings.Shortcuts)
					{
						if (shortcut.MatchesShortcut(virtualKey, shiftDown, controlDown, altDown))
						{
							_recorder.OnCaptureShortcutPressed();
							break;
						}
					}
				}
				catch (Exception exception)
				{
					AppLogger.Log("Card recorder: key watch: " + exception.Message);
				}
			}
			return CallNextHookEx(0, hookCode, wParam, lParam);
		}

		public void Dispose()
		{
			if (_hookThreadId != 0)
			{
				PostThreadMessageW(_hookThreadId, 18u, 0, 0);
			}
		}

		[DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
		private static extern nint SetWindowsHookExW(int hookId, LowLevelKeyboardProc callback, nint moduleHandle, uint threadId);

		[DllImport("user32.dll", EntryPoint = "UnhookWindowsHookEx")]
		private static extern bool UnhookWindowsHookEx(nint hook);

		[DllImport("user32.dll", EntryPoint = "CallNextHookEx")]
		private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

		[DllImport("user32.dll", EntryPoint = "GetMessageW")]
		private static extern int GetMessageW(out CardRecorderHookMessage message, nint hwnd, uint filterMin, uint filterMax);

		[DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
		private static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

		[DllImport("user32.dll", EntryPoint = "GetAsyncKeyState")]
		private static extern short GetAsyncKeyState(int virtualKey);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
		private static extern nint GetModuleHandleW(string? moduleName);

		[DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")]
		private static extern uint GetCurrentThreadId();
	}

	private const string ShadowPlayRegistryPath = "Software\\NVIDIA Corporation\\Global\\ShadowPlay\\NVSPCAPS";

	private const string ShadowPlayEnabledValueName = "IsShadowPlayEnabledUser";

	private const string ReplayRunningValueName = "{1B1D3DAA-601D-49E5-8508-81736CA28C6D}";

	private const string OverlayWindowClass = "CEF-OSC-WIDGET";

	private const string OverlayWindowTitle = "NVIDIA GeForce Overlay DT";

	private const double PollIntervalSeconds = 1.0;

	private const double RetryIntervalSeconds = 30.0;

	private const int InitialLogReadBytes = 262144;

	private const int MaxLogReadBytes = 2097152;

	private static readonly string _shareSettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NVIDIA Corporation", "NVIDIA Overlay", "ShareSettings.json");

	private static readonly string _captureLogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NVIDIA Corporation", "ShadowPlay", "CaptureCore.log");

	private double _nextPollSeconds;

	private bool _registryKeyPresent;

	private RegistryWatch? _registryWatch;

	private int _registryChanged = 1;

	private bool _overlayEnabled;

	private bool _replayRunning;

	private bool _overlayPanelOpen;

	private ShareSettings _shareSettings = ShareSettings.Default;

	private DateTime _settingsLastWriteUtc;

	private CaptureLogState _captureLogState;

	private long _logReadOffset = -1L;

	private string _partialLogLine = "";

	private long _lastShortcutTicks = long.MinValue;

	private CardRecorderKeyHook? _keyHook;

	public event Action? CaptureShortcutPressed;

	private static readonly bool _forceReplayForTesting = Environment.GetEnvironmentVariable("GLIMBAR_TEST_REPLAY_ON") == "1";

	private bool _loggedSourceAvailability;

	private bool _loggedMissingReplayValue;

	public CardRecorderService()
	{
		StartRegistryWatch();
	}

	private void StartRegistryWatch()
	{
		if (_registryWatch != null)
		{
			return;
		}
		try
		{
			RegistryWatch watch = new RegistryWatch(ShadowPlayRegistryPath);
			if (watch.IsOpen())
			{
				watch.Changed += () => Volatile.Write(ref _registryChanged, 1);
				_registryWatch = watch;
			}
			else
			{
				watch.Dispose();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Card recorder: registry watch could not start: " + exception.Message);
		}
	}

	public bool HasRecordingIndicators()
	{
		return CaptureRecorderState.HasCaptureActivity(CurrentState);
	}

	public string DescribeRecordingIndicators()
	{
		return CaptureRecorderState.DescribeCaptureActivity(CurrentState);
	}

	public bool IsInstantReplayEnabled()
	{
		if (!_forceReplayForTesting)
		{
			return CaptureRecorderState.IsReplayActiveOrEnabled(CurrentState);
		}
		return true;
	}

	public bool IsOverlayEnabled()
	{
		return _overlayEnabled;
	}

	public static bool IsShadowPlayEnabled()
	{
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\NVIDIA Corporation\\Global\\ShadowPlay\\NVSPCAPS");
			return registryKey != null && IsRegistryFlagSet(registryKey.GetValue("IsShadowPlayEnabledUser"));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
		{
			return false;
		}
	}

	private CaptureSnapshot CurrentState
	{
		get
		{
			bool overlayEnabled = _overlayEnabled;
			var settings = _shareSettings;
			var logState = _captureLogState;
			bool replayRunning = _replayRunning;
			bool panelOpen = _overlayPanelOpen;
			long now = Environment.TickCount64;
			long lastShortcut = Interlocked.Read(in _lastShortcutTicks);
			return new CaptureSnapshot(overlayEnabled, settings, logState, replayRunning, panelOpen,
				CaptureRecorderState.GetSecondsSinceShortcut(now, lastShortcut != long.MinValue ? lastShortcut : null));
		}
	}

	public bool PollIfDue(double nowSeconds)
	{
		bool registryChanged = _registryKeyPresent && Interlocked.Exchange(ref _registryChanged, 0) != 0;
		if (nowSeconds < _nextPollSeconds && !registryChanged)
		{
			return false;
		}
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\NVIDIA Corporation\\Global\\ShadowPlay\\NVSPCAPS");
			_registryKeyPresent = registryKey != null;
			if (_registryKeyPresent)
			{
				StartRegistryWatch();
			}
			_nextPollSeconds = nowSeconds + (_registryKeyPresent ? 1.0 : 30.0);
			if (registryKey == null)
			{
				_overlayPanelOpen = _replayRunning = _overlayEnabled = false;
				return true;
			}
			_overlayEnabled = IsRegistryFlagSet(registryKey.GetValue("IsShadowPlayEnabledUser"));
			_replayRunning = IsRegistryFlagSet(registryKey.GetValue("{1B1D3DAA-601D-49E5-8508-81736CA28C6D}"));
			if (!_overlayEnabled)
			{
				_overlayPanelOpen = false;
				_nextPollSeconds = nowSeconds + (_registryWatch?.IsOpen() == true ? RetryIntervalSeconds : 5.0);
				return true;
			}
			RefreshShareSettings();
			ReadNewCaptureLogEntries();
			LogSourceAvailabilityOnce(registryKey);
			nint overlayWindow = FindOverlayWindow("CEF-OSC-WIDGET", "NVIDIA GeForce Overlay DT");
			_overlayPanelOpen = overlayWindow != 0 && CaptureRecorderState.IsOverlayPanelOpen(Win32NativeApi.IsWindowVisible(overlayWindow), (int)Win32NativeApi.GetWindowLongPtr(overlayWindow, -20));
			LogMissingReplayValueOnce(registryKey);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
		{
			_nextPollSeconds = nowSeconds + 30.0;
			AppLogger.Log("Card recorder: " + exception.Message);
		}
		return true;
	}

	public void SetShortcutMonitoringEnabled(bool enabled)
	{
		enabled &= _overlayEnabled;
		if (enabled && _keyHook == null)
		{
			_keyHook = new CardRecorderKeyHook(this);
		}
		else if (!enabled && _keyHook != null)
		{
			_keyHook.Dispose();
			_keyHook = null;
		}
	}

	private static bool IsRegistryFlagSet(object? value)
	{
		if (!(value is byte[] bytes))
		{
			if (value is int registryValue)
			{
				return registryValue != 0;
			}
			return false;
		}
		return bytes.Length != 0 && bytes[0] != 0;
	}

	private void RefreshShareSettings()
	{
		FileInfo fileInfo = new FileInfo(_shareSettingsPath);
		if (!fileInfo.Exists)
		{
			_shareSettings = ShareSettings.Default;
		}
		else
		{
			if (fileInfo.LastWriteTimeUtc == _settingsLastWriteUtc)
			{
				return;
			}
			_settingsLastWriteUtc = fileInfo.LastWriteTimeUtc;
			using FileStream stream = new FileStream(_shareSettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			using StreamReader streamReader = new StreamReader(stream);
			_shareSettings = CaptureRecorderState.ParseShareSettings(streamReader.ReadToEnd());
		}
	}

	private void ReadNewCaptureLogEntries()
	{
		if (!File.Exists(_captureLogPath))
		{
			return;
		}
		using FileStream fileStream = new FileStream(_captureLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		long length = fileStream.Length;
		if (_logReadOffset < 0)
		{
			_logReadOffset = Math.Max(0L, length - 262144);
			_partialLogLine = "";
		}
		else if (length < _logReadOffset)
		{
			_logReadOffset = 0L;
			_partialLogLine = "";
		}
		if (length == _logReadOffset)
		{
			return;
		}
		fileStream.Position = Math.Max(_logReadOffset, length - 2097152);
		int readLength = (int)(length - fileStream.Position);
		byte[] bytes = ArrayPool<byte>.Shared.Rent(readLength);
		string logText;
		try
		{
			int count = fileStream.ReadAtLeast(bytes, readLength, throwOnEndOfStream: false);
			_logReadOffset = fileStream.Position;
			logText = _partialLogLine + Encoding.UTF8.GetString(bytes, 0, count);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(bytes);
		}
		int lastLineBreak = logText.LastIndexOf('\n');
		_partialLogLine = ((lastLineBreak < 0) ? logText : logText.Substring(lastLineBreak + 1));
		if (lastLineBreak >= 0)
		{
			string[] completeLines = logText.Substring(0, lastLineBreak).Split('\n');
			foreach (string line in completeLines)
			{
				_captureLogState = _captureLogState.ApplyLogLine(line);
			}
		}
	}

	private void LogSourceAvailabilityOnce(RegistryKey registryKey)
	{
		if (!_loggedSourceAvailability)
		{
			_loggedSourceAvailability = true;
			AppLogger.Log(CaptureRecorderState.DescribeCaptureDataSources(registryKey.GetValue("{1B1D3DAA-601D-49E5-8508-81736CA28C6D}") != null, File.Exists(_shareSettingsPath), File.Exists(_captureLogPath)));
		}
	}

	private void LogMissingReplayValueOnce(RegistryKey registryKey)
	{
		if (!_loggedMissingReplayValue && CaptureRecorderState.ShouldReportMissingReplayRegistryValue(CurrentState, registryKey.GetValue("{1B1D3DAA-601D-49E5-8508-81736CA28C6D}") != null))
		{
			_loggedMissingReplayValue = true;
			AppLogger.Log("Card recorder: Instant Replay is on (" + CaptureRecorderState.DescribeCaptureActivity(CurrentState) + "), and NVIDIA's registry has no value for it: a changed NVIDIA app");
		}
	}

	private static nint FindOverlayWindow(string className, string windowTitle)
	{
		return FindWindowW(className, windowTitle);
	}

	private void OnCaptureShortcutPressed()
	{
		Interlocked.Exchange(ref _lastShortcutTicks, Environment.TickCount64);
		CaptureShortcutPressed?.Invoke();
	}

	public void Dispose()
	{
		_registryWatch?.Dispose();
		_registryWatch = null;
		_keyHook?.Dispose();
		_keyHook = null;
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")]
	private static extern nint FindWindowW(string? className, string? windowName);
}
