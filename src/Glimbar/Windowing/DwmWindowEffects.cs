using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal static class DwmWindowEffects
{
	private struct AccentPolicy
	{
		public AccentPolicy() { }
		public int State;

		public int Flags;

		public uint GradientColor;

		public int AnimationId = default;
	}

	private struct WindowCompositionAttributeData
	{
		public int Attribute;

		public nint Data;

		public int Size;
	}

	private const int _darkModeAttribute = 20;

	private const int _cornerPreferenceAttribute = 33;

	private const int _systemBackdropAttribute = 38;

	private const int _roundCornerPreference = 2;

	private const int _transientBackdropType = 3;

	private const int _acrylicBlurAccent = 4;

	private const int _accentPolicyAttribute = 19;

	[DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
	private static extern int DwmSetWindowAttribute(nint hWnd, int attribute, ref int value, int size);

	[DllImport("user32.dll", EntryPoint = "SetWindowCompositionAttribute")]
	private static extern int SetWindowCompositionAttribute(nint hWnd, ref WindowCompositionAttributeData data);

	public static bool SupportsRoundedCorners()
	{
		return Environment.OSVersion.Version.Build >= 22000;
	}

	private static bool SupportsSystemBackdrop()
	{
		return Environment.OSVersion.Version.Build >= 22621;
	}

	public static bool ApplyBackdropEffect(Window window, uint tintColor, bool rounded = true, bool dark = true)
	{
		if (!(PresentationSource.FromVisual(window) is HwndSource hwndSource))
		{
			return false;
		}
		hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
		nint handle = hwndSource.Handle;
		int darkMode = dark ? 1 : 0;
		DwmSetWindowAttribute(handle, _darkModeAttribute, ref darkMode, 4);
		if (SupportsRoundedCorners())
		{
			int corners = rounded ? _roundCornerPreference : 1;
			DwmSetWindowAttribute(handle, _cornerPreferenceAttribute, ref corners, 4);
		}
		if (SupportsSystemBackdrop())
		{
			int backdrop = _transientBackdropType;
			if (DwmSetWindowAttribute(handle, _systemBackdropAttribute, ref backdrop, 4) == 0)
			{
				return true;
			}
		}
		AccentPolicy structure = new AccentPolicy
		{
			State = _acrylicBlurAccent,
			Flags = 2,
			GradientColor = tintColor
		};
		int policySize = Marshal.SizeOf<AccentPolicy>();
		nint buffer = Marshal.AllocHGlobal(policySize);
		try
		{
			Marshal.StructureToPtr(structure, buffer, fDeleteOld: false);
			WindowCompositionAttributeData attributes = new WindowCompositionAttributeData
			{
				Attribute = _accentPolicyAttribute,
				Data = buffer,
				Size = policySize
			};
			return SetWindowCompositionAttribute(handle, ref attributes) != 0;
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
		}
	}
}
