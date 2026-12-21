using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Glimbar.Core.Common;
using Microsoft.Win32;

namespace Glimbar.Platform.Interop;

internal static class KeyboardLayoutService
{
	private const uint InputLanguageChangeRequest = 80u;
	private const uint ChineseInputMode = 1u;
	private const uint InputMethodControlMessage = 0x0283;
	private const nuint GetConversionModeCommand = 1u;
	private const nuint SetConversionModeCommand = 2u;
	private const nuint GetOpenStatusCommand = 5u;
	private const nuint SetOpenStatusCommand = 6u;
	private const uint AbortIfHung = 2u;
	private const uint InputMethodTimeoutMs = 100u;
	private const int InputDescriptionCapacity = 256;
	private static readonly Guid KeyboardCategory = new("34745c63-b2f0-4784-8b67-5e12c8701a31");
	private static readonly Guid MicrosoftPinyinClass = new("81d4e9c9-1d3b-41bc-9e6c-4b40bf79e35e");
	private static readonly Guid MicrosoftPinyinProfile = new("fa550b04-5ad7-411f-a5ac-ca038ec515d7");
	private static readonly object InputModeSync = new();
	private static readonly KeyboardInputModeCache InputModes = new();
	private static (ushort Language, long Expires, bool OnlyPinyin) _configuredProfile;

	public static int GetLoadedLayoutCount() => GetKeyboardLayoutList(0, null);

	public static bool HasLoadedLayouts(int layoutCount) => layoutCount > 0;

	public static long[] GetLoadedLayouts()
	{
		int layoutCount = GetLoadedLayoutCount();
		if (!HasLoadedLayouts(layoutCount))
		{
			return Array.Empty<long>();
		}
		nint[] layouts = new nint[layoutCount];
		layoutCount = GetKeyboardLayoutList(layoutCount, layouts);
		if (layoutCount <= 0)
		{
			return Array.Empty<long>();
		}
		long[] result = new long[layoutCount];
		for (int index = 0; index < layoutCount; index++)
		{
			result[index] = layouts[index];
		}
		return result;
	}

	public static long GetWindowLayout(nint hwnd)
	{
		return GetKeyboardLayout(hwnd != 0 ? GetWindowThreadProcessId(hwnd, out _) : 0u);
	}

	public static long PollWindowLayout(int layoutCount, nint hwnd, long previousLayout)
	{
		if (!HasLoadedLayouts(layoutCount))
			return 0;
		// With only one loaded layout the calling thread also has the right HKL, even at startup.
		if (hwnd == 0 && layoutCount > 1)
			return previousLayout;

		uint threadId = hwnd != 0 ? GetWindowThreadProcessId(hwnd, out _) : 0;
		long layout = (long)GetKeyboardLayout(threadId);
		bool chinese = LanguageTag.IsSimplifiedChineseLayout(layout);
		// The focus target is the HUD's window identity, so it must stay the same across
		// layout switches on one focused control; only focus moves change it.
		nint focusedWindow = threadId != 0 ? GetFocusedWindow(threadId) : 0;
		if (focusedWindow == 0)
			focusedWindow = hwnd;

		lock (InputModeSync)
		{
			InputModes.SelectTarget(focusedWindow, layout, Environment.TickCount64);
			if (chinese && InputModes.BeginRead(threadId) is { } request)
			{
				if (!ThreadPool.QueueUserWorkItem(ReadInputMode, request, preferLocal: false))
					InputModes.CompleteRead(request, null, null, Environment.TickCount64);
			}
		}
		return layout;
	}

	public static (bool? ChineseMode, bool IsMicrosoftPinyin, bool ModeFresh, nint TargetWindow) GetCachedInputMode(long layout)
	{
		lock (InputModeSync)
		{
			var cached = InputModes.Get(layout, Environment.TickCount64);
			return LanguageTag.IsSimplifiedChineseLayout(layout)
				? cached
				: (null, false, false, cached.TargetWindow);
		}
	}

	public static bool TryToggleChineseInputMode(nint hwnd)
	{
		if (hwnd == 0)
			return false;

		uint threadId = GetWindowThreadProcessId(hwnd, out _);
		if (threadId == 0)
			return false;

		long layout = (long)GetKeyboardLayout(threadId);
		if (!LanguageTag.IsSimplifiedChineseLayout(layout))
			return false;

		nint focusedWindow = GetFocusedWindow(threadId);
		if (focusedWindow == 0)
			return false;

		return ThreadPool.QueueUserWorkItem(static state => ToggleChineseInputMode((InputModeToggleRequest)state!),
			new InputModeToggleRequest(threadId, layout, focusedWindow));
	}

	public static bool IsMicrosoftPinyinDescription(string? description) =>
		!string.IsNullOrWhiteSpace(description) &&
		(description.Contains("Microsoft Pinyin", StringComparison.OrdinalIgnoreCase) ||
		 description.Contains("微软拼音", StringComparison.Ordinal));

	public static string GetLayoutDescription(long layout)
	{
		if (layout == 0L)
			return "";
		var description = new StringBuilder(InputDescriptionCapacity);
		return ImmGetDescription((nint)layout, description, (uint)description.Capacity) > 0
			? description.ToString().Trim()
			: "";
	}

	internal static bool IsMicrosoftPinyinProfile(long layout, ushort language, Guid classId, Guid profileId) =>
		LanguageTag.IsSimplifiedChineseLayout(layout) && (ushort)layout == language &&
		classId == MicrosoftPinyinClass && profileId == MicrosoftPinyinProfile;

	internal static bool? IsMicrosoftPinyinLayout(long layout)
	{
		if (!LanguageTag.IsSimplifiedChineseLayout(layout))
			return false;

		var description = new StringBuilder(InputDescriptionCapacity);
		if (ImmGetDescription((nint)layout, description, (uint)description.Capacity) > 0)
			return IsMicrosoftPinyinDescription(description.ToString());

		// A background reader's active TSF language can differ from the foreground
		// window's. For a plain HKL, a single configured profile is unambiguous.
		if (((layout >> 16) & 0xFFFF) == (ushort)layout && HasOnlyPinyinProfile((ushort)layout))
			return true;

		// Modern text services can share a plain zh-CN HKL and have no IMM description.
		// Identify the active keyboard profile, not just an installed IME or the language.
		InputProcessorProfiles? profiles = null;
		try
		{
			profiles = new InputProcessorProfiles();
			if (((ITfInputProcessorProfileMgr)profiles).GetActiveProfile(in KeyboardCategory, out var active) == 0 &&
				active.ProfileType == 1 && active.Language == (ushort)layout &&
				(active.Substitute == 0 || active.Substitute == (nint)layout))
				return IsMicrosoftPinyinProfile(layout, active.Language, active.ClassId, active.ProfileId);
			return null;
		}
		catch (COMException)
		{
			return null;
		}
		finally
		{
			if (profiles != null)
				Marshal.ReleaseComObject(profiles);
		}
	}

	private static bool HasOnlyPinyinProfile(ushort language)
	{
		long now = Environment.TickCount64;
		lock (InputModeSync)
		{
			if (_configuredProfile.Language == language && now < _configuredProfile.Expires)
				return _configuredProfile.OnlyPinyin;
		}
		bool onlyPinyin = false;
		try
		{
			using var profiles = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile");
			if (profiles != null)
			{
				var identifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				foreach (string name in profiles.GetSubKeyNames())
				{
					using var locale = profiles.OpenSubKey(name);
					if (locale == null) continue;
					foreach (string id in locale.GetValueNames())
						if (locale.GetValue(id) is int enabled && enabled != 0)
							identifiers.Add(id);
				}
				onlyPinyin = IsOnlyPinyinProfile(language, identifiers);
			}
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException or System.IO.IOException or System.Security.SecurityException)
		{
			// Use the active TSF profile when user settings are unavailable.
		}
		lock (InputModeSync)
			_configuredProfile = (language, now + 30000, onlyPinyin);
		return onlyPinyin;
	}

	internal static bool IsOnlyPinyinProfile(ushort language, IEnumerable<string> identifiers)
	{
		string prefix = $"{language:X4}:";
		string expected = $"{prefix}{MicrosoftPinyinClass:B}{MicrosoftPinyinProfile:B}";
		bool found = false;
		foreach (string id in identifiers)
		{
			if (!id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
			if (!id.Equals(expected, StringComparison.OrdinalIgnoreCase)) return false;
			found = true;
		}
		return found;
	}

	internal static uint ToggleNativeInputMode(uint conversionMode, bool? isOpen = null) =>
		isOpen == false ? conversionMode | ChineseInputMode : conversionMode ^ ChineseInputMode;

	internal static bool? DecodeInputMode(bool? isOpen, uint? conversionMode) =>
		isOpen == false ? false : conversionMode is { } mode ? (mode & ChineseInputMode) != 0 : null;

	internal static bool TryDecodeInputModeResult(bool sendSucceeded, long messageResult, out bool chineseMode)
	{
		chineseMode = sendSucceeded && (messageResult & ChineseInputMode) != 0;
		return sendSucceeded;
	}

	internal static bool IsSetConversionModeSuccessful(bool sendSucceeded, long messageResult) =>
		sendSucceeded && messageResult == 0;

	internal static bool IsToggleTargetCurrent(uint expectedThreadId, uint foregroundThreadId,
		long expectedLayout, long currentLayout, nint expectedFocusWindow, nint currentFocusWindow) =>
		expectedThreadId != 0 && foregroundThreadId == expectedThreadId &&
		expectedLayout == currentLayout && expectedFocusWindow != 0 && currentFocusWindow == expectedFocusWindow;

	public static bool TryRequestLayoutChange(nint hwnd, long layoutHandle)
	{
		if (hwnd != 0)
		{
			return PostMessageW(hwnd, InputLanguageChangeRequest, 0u, (nint)layoutHandle);
		}
		return false;
	}

	private static nint GetFocusedWindow(uint threadId)
	{
		var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
		return GetGUIThreadInfo(threadId, ref info) ? info.FocusWindow : 0;
	}

	private static bool TryGetInputMethodValue(nint imeWindow, nuint command, out nint value) =>
		SendMessageTimeoutW(imeWindow, InputMethodControlMessage, command, 0, AbortIfHung,
			InputMethodTimeoutMs, out value) != 0;

	private static bool? ReadChineseMode(nint imeWindow)
	{
		bool? isOpen = TryGetInputMethodValue(imeWindow, GetOpenStatusCommand, out nint open) ? open != 0 : null;
		if (isOpen == false) return false;
		uint? conversion = TryGetInputMethodValue(imeWindow, GetConversionModeCommand, out nint value)
			? (uint)value : null;
		return DecodeInputMode(isOpen, conversion);
	}

	private static bool IsReadTargetCurrent(KeyboardInputModeCache.Request request) =>
		GetWindowThreadProcessId(request.Window, out _) == request.ThreadId &&
		(long)GetKeyboardLayout(request.ThreadId) == request.Layout && GetFocusedWindow(request.ThreadId) == request.Window;

	private static void ReadInputMode(KeyboardInputModeCache.Request request)
	{
		bool? mode = null;
		bool? isPinyin = null;
		try
		{
			if (IsReadTargetCurrent(request))
			{
				isPinyin = IsMicrosoftPinyinLayout(request.Layout);
				nint imeWindow = ImmGetDefaultIMEWnd(request.Window);
				if (imeWindow != 0) mode = ReadChineseMode(imeWindow);
				if (!IsReadTargetCurrent(request))
				{
					mode = null;
					isPinyin = null;
				}
			}
		}
		catch (Exception)
		{
			// A failed foreground IME query only leaves the mode unknown; it never affects taskbar input.
		}

		lock (InputModeSync)
		{
			InputModes.CompleteRead(request, mode, isPinyin, Environment.TickCount64);
		}
	}

	private static void ToggleChineseInputMode(InputModeToggleRequest request)
	{
		try
		{
			if (!IsToggleRequestCurrent(request))
				return;

			nint imeWindow = ImmGetDefaultIMEWnd(request.FocusWindow);
			if (imeWindow == 0)
				return;

			nint getSendStatus = SendMessageTimeoutW(imeWindow, InputMethodControlMessage,
				GetConversionModeCommand, 0, AbortIfHung, InputMethodTimeoutMs, out nint getMessageResult);
			if (!TryDecodeInputModeResult(getSendStatus != 0, (long)getMessageResult, out _))
				return;

			bool? isOpen = TryGetInputMethodValue(imeWindow, GetOpenStatusCommand, out nint open) ? open != 0 : null;
			uint nextMode = ToggleNativeInputMode((uint)getMessageResult, isOpen);
			bool nextChinese = (nextMode & ChineseInputMode) != 0;
			if (!IsToggleRequestCurrent(request))
				return;

			nint setSendStatus = SendMessageTimeoutW(imeWindow, InputMethodControlMessage, SetConversionModeCommand,
				(nint)nextMode, AbortIfHung, InputMethodTimeoutMs, out nint setMessageResult);
			if (!IsSetConversionModeSuccessful(setSendStatus != 0, (long)setMessageResult))
				return;
			if (nextChinese && isOpen == false)
			{
				if (!IsToggleRequestCurrent(request)) return;
				nint openSendStatus = SendMessageTimeoutW(imeWindow, InputMethodControlMessage, SetOpenStatusCommand,
					1, AbortIfHung, InputMethodTimeoutMs, out nint openResult);
				if (!IsSetConversionModeSuccessful(openSendStatus != 0, (long)openResult)) return;
			}

			bool? confirmedMode = ReadChineseMode(imeWindow);
			if (!IsToggleRequestCurrent(request)) return;

			lock (InputModeSync)
			{
				InputModes.PublishToggle(request.FocusWindow, request.Layout, confirmedMode, Environment.TickCount64);
			}
		}
		catch (Exception)
		{
			// The focused window can disappear before the asynchronous mode request runs.
		}
	}

	private static bool IsToggleRequestCurrent(InputModeToggleRequest request)
	{
		uint foregroundThreadId = GetWindowThreadProcessId(GetForegroundWindow(), out _);
		long currentLayout = (long)GetKeyboardLayout(request.ThreadId);
		nint currentFocusWindow = GetFocusedWindow(request.ThreadId);
		return IsToggleTargetCurrent(request.ThreadId, foregroundThreadId, request.Layout, currentLayout,
			request.FocusWindow, currentFocusWindow);
	}

	private readonly record struct InputModeToggleRequest(uint ThreadId, long Layout, nint FocusWindow);

	[ComImport, Guid("33c53a50-f456-4884-b049-85fd643ecfed")]
	private class InputProcessorProfiles { }

	[ComImport, Guid("71c6e74c-0f28-11d8-a82a-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ITfInputProcessorProfileMgr
	{
		// Preceding vtable slots in msctf.h. Only GetActiveProfile is used.
		void ActivateProfile(uint type, ushort language, in Guid clsid, in Guid profile, nint layout, uint flags);
		void DeactivateProfile(uint type, ushort language, in Guid clsid, in Guid profile, nint layout, uint flags);
		void GetProfile(uint type, ushort language, in Guid clsid, in Guid profile, nint layout, out InputProcessorProfile result);
		void EnumProfiles(ushort language, out nint profiles);
		void ReleaseInputProcessor(in Guid clsid, uint flags);
		void RegisterProfile(in Guid clsid, ushort language, in Guid profile, nint description, uint length,
			nint iconFile, uint iconFileLength, uint iconIndex, nint substitute, uint preferredLayout, int enabled, uint flags);
		void UnregisterProfile(in Guid clsid, ushort language, in Guid profile, uint flags);
		[PreserveSig]
		int GetActiveProfile(in Guid category, out InputProcessorProfile result);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct InputProcessorProfile
	{
		public uint ProfileType;
		public ushort Language;
		public Guid ClassId;
		public Guid ProfileId;
		public Guid Category;
		public nint Substitute;
		public uint Capabilities;
		public nint Layout;
		public uint Flags;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct GuiThreadInfo
	{
		public uint Size;
		public uint Flags;
		public nint ActiveWindow;
		public nint FocusWindow;
		public nint CaptureWindow;
		public nint MenuOwnerWindow;
		public nint MoveSizeWindow;
		public nint CaretWindow;
		public int CaretLeft;
		public int CaretTop;
		public int CaretRight;
		public int CaretBottom;
	}

	[DllImport("user32.dll", EntryPoint = "GetKeyboardLayoutList")]
	private static extern int GetKeyboardLayoutList(int bufferLength, [Out] nint[]? layouts);

	[DllImport("user32.dll", EntryPoint = "GetKeyboardLayout")]
	private static extern nint GetKeyboardLayout(uint threadId);

	[DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

	[DllImport("user32.dll", EntryPoint = "GetGUIThreadInfo")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

	[DllImport("user32.dll", EntryPoint = "PostMessageW")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);

	[DllImport("imm32.dll", EntryPoint = "ImmGetDescriptionW", CharSet = CharSet.Unicode)]
	private static extern uint ImmGetDescription(nint keyboardLayout, StringBuilder description, uint bufferLength);

	[DllImport("imm32.dll", EntryPoint = "ImmGetDefaultIMEWnd")]
	private static extern nint ImmGetDefaultIMEWnd(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
	private static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nuint wParam, nint lParam,
		uint flags, uint timeout, out nint result);
}
