using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.App.Features.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

[Collection("Settings language")]
public sealed class MenuBarCardHostTests
{
    [Fact]
    public void ClosingReleasesTheViewButReopeningKeepsTheNativeHost() => RunSta(() =>
    {
        var window = OffscreenWindow();
        int closed = 0, released = 0;
        window.Closed += (_, _) => closed++;
        var slot = Slot();
        var menu = new MenuBarCardWindow(window, slot, () => true, () => true);
        var theme = ThemePalette.Resolve("black", "blue");
        var icons = new WindowIconService();
        TrayCardView Create()
        {
            var view = new TrayCardView(theme, TrayCardKind.Sound, icons, menu.Dismiss);
            view.SoundControls(() => { }, _ => { }, () => false, () => { });
            view.Released += () => released++;
            return view;
        }
        try
        {
            var first = Create();
            menu.Show(slot, theme, first, 1);
            var handle = new WindowInteropHelper(window).Handle;
            Assert.NotEqual(0, handle);
            Assert.True(window.IsVisible);
            menu.Dismiss();
            Assert.False(window.IsVisible);
            Assert.False(first.Active);
            Assert.Null(menu.View);
            Assert.Null(menu.Theme);
            Assert.Null(menu.Anchor);
            Assert.Equal(1, released);
            Assert.Equal(0, closed);
            var next = Create();
            menu.Show(slot, theme, next, 1);
            Assert.Equal(handle, new WindowInteropHelper(window).Handle);
            Assert.Same(next, menu.View);
            Assert.True(next.Active);
            Assert.True(menu.OnSameDisplay(slot));
            Assert.False(menu.OnSameDisplay(new(slot.Left, slot.Top + 40, slot.Right, slot.Bottom + 40)));
            menu.Dismiss();
            Assert.Equal(2, released);
        }
        finally { window.Close(); }
        Assert.Equal(1, closed);
    });

    [Fact]
    public void ReopeningDuringCloseKeepsTheSpringAndReleasesReplacedContent() => RunSta(() =>
    {
        var window = OffscreenWindow();
        var slot = Slot();
        bool snap = true;
        var menu = new MenuBarCardWindow(window, slot, () => snap, () => true);
        var theme = ThemePalette.Resolve("black", "blue");
        var icons = new WindowIconService();
        var first = new TrayCardView(theme, TrayCardKind.Sound, icons, menu.Dismiss);
        first.SoundControls(() => { }, _ => { }, () => false, () => { });
        try
        {
            menu.Show(slot, theme, first, 1);
            var handle = new WindowInteropHelper(window).Handle;
            snap = false;
            if (!SystemParameters.ClientAreaAnimation) return;
            var motion = (MenuBarCardMotion)typeof(MenuBarCardWindow).GetField("_motion", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(menu)!;
            menu.Dismiss();
            motion.Step(.045f);
            var frame = (motion.Width, motion.Height, motion.Reveal);
            Assert.True(window.IsVisible);
            Assert.True(first.Active);
            menu.Show(slot, theme, first, 1);
            Assert.Equal(frame, (motion.Width, motion.Height, motion.Reveal));
            Assert.Same(first, menu.View);
            Assert.Equal(handle, new WindowInteropHelper(window).Handle);
            menu.Dismiss();
            var replacement = new TrayCardView(theme, TrayCardKind.Sound, icons, menu.Dismiss);
            replacement.SoundControls(() => { }, _ => { }, () => false, () => { });
            menu.Show(slot, theme, replacement, 1);
            Assert.False(first.Active);
            Assert.True(replacement.Active);
            Assert.Same(replacement, menu.View);
            snap = true;
            menu.Dismiss();
            Assert.False(replacement.Active);
            Assert.False(window.IsVisible);
            Assert.Null(menu.View);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void DelayedRenderAdvancesTheOriginalSpringByElapsedTime() => RunSta(() =>
    {
        var window = OffscreenWindow();
        var slot = Slot();
        var menu = new MenuBarCardWindow(window, slot, () => false, () => true);
        var view = new TrayCardView(ThemePalette.Resolve("black", "blue"), TrayCardKind.Sound, new WindowIconService(), menu.Dismiss);
        view.SoundControls(() => { }, _ => { }, () => false, () => { });
        try
        {
            menu.Show(slot, ThemePalette.Resolve("black", "blue"), view, 1);
            if (!SystemParameters.ClientAreaAnimation) return;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var motion = (MenuBarCardMotion)typeof(MenuBarCardWindow).GetField("_motion", flags)!.GetValue(menu)!;
            motion.Close(reduceMotion: true);
            motion.Open(0, view.Width, view.DesiredSize.Height, 0);
            var expected = new MenuBarCardMotion();
            expected.Open(0, view.Width, view.DesiredSize.Height, 0);
            expected.Step(.1f);
            typeof(MenuBarCardWindow).GetField("_lastRenderTime", flags)!.SetValue(menu, TimeSpan.Zero);
            var frame = Activator.CreateInstance(typeof(RenderingEventArgs), flags, null, [TimeSpan.FromMilliseconds(100)], null);
            typeof(MenuBarCardWindow).GetMethod("Render", flags)!.Invoke(menu, [null, frame]);
            Assert.Equal(expected.Width, motion.Width, 3);
            Assert.Equal(expected.Height, motion.Height, 3);
            Assert.Equal(expected.Reveal, motion.Reveal, 3);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ThemeInstancesShareOnlyFixedFontFamilies() => RunSta(() =>
    {
        var icons = new WindowIconService();
        var dark = new ThemeService(icons);
        var light = new ThemeService(icons);
        dark.ApplyMenuPalette(ThemePalette.Resolve("black", "blue"));
        light.ApplyMenuPalette(ThemePalette.Resolve("purewhite", "lilac"));
        Assert.Same(dark.BodyFontFamily, light.BodyFontFamily);
        Assert.Same(dark.MonoFontFamily, light.MonoFontFamily);
        Assert.NotEqual(dark.GetSurfaceColor(), light.GetSurfaceColor());
        Assert.NotEqual(dark.LightSurface, light.LightSurface);
    });

    [Fact]
    public void FontFamiliesStayLocalToTheirUiThread() => RunSta(() =>
    {
        var theme = new ThemeService(new WindowIconService());
        RunSta(() =>
        {
            var other = new ThemeService(new WindowIconService());
            Assert.NotSame(theme.BodyFontFamily, other.BodyFontFamily);
            Assert.NotSame(theme.MonoFontFamily, other.MonoFontFamily);
        });
    });

    private static SKRectI Slot()
    {
        var area = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        return new(area.Left + 80, area.Top, area.Left + 112, area.Top + 32);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public nint Window, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    private static Window OffscreenWindow()
    {
        var window = new Window { AllowsTransparency = true, WindowStyle = WindowStyle.None,
            ShowActivated = false, ShowInTaskbar = false, Background = Brushes.Transparent, Width = 352 };
        window.SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)!.AddHook(
            (nint handle, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                if (message == 0x0046)
                {
                    var position = Marshal.PtrToStructure<WindowPosition>(lParam);
                    position.X = position.Y = -30000;
                    position.Flags &= ~2u;
                    Marshal.StructureToPtr(position, lParam, false);
                }
                return 0;
            });
        return window;
    }

    private static void RunSta(Action check)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { check(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }
}
