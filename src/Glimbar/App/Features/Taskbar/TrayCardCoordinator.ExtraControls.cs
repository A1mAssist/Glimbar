using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Glimbar.Platform.Windows;
using Glimbar.Scene;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	internal sealed record CenterSystemActions(Func<ControlAction, Task<ControlActionState>> Read,
		Func<ControlAction, bool, Task<ControlActionState>> Toggle, Func<ControlAction, Task<bool>> Open);

	// These controls share the card's lifetime, but only query Windows on disclosure or interaction.
	private Action BuildExtraControls(UniformGrid grid, CenterSystemActions? system)
	{
		Action refresh = () => { };
		void Add(ControlAction action, GlimbarIcon icon, string name)
		{
			var glyph = (System.Windows.Shapes.Shape)Icon(icon, 19);
			var disc = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = glyph };
			var title = Label(name, 12, true);
			var detail = Label("", 11);
			title.TextAlignment = detail.TextAlignment = TextAlignment.Center;
			title.TextWrapping = detail.TextWrapping = TextWrapping.NoWrap;
			title.Margin = new Thickness(0, 3, 0, 0);
			detail.Margin = new Thickness(0, 1, 0, 0);
			var button = new Border
			{
				Background = Brushes.Transparent,
				CornerRadius = new CornerRadius(13),
				Padding = new Thickness(1, 6, 1, 7),
				Child = new StackPanel { Children = { disc, title, detail } }
			};
			grid.Children.Add(button);
			ControlActionState state = default;
			void Describe(string text)
			{
				detail.Text = text;
				AutomationProperties.SetHelpText(button, text);
			}
			void Display(string? error = null)
			{
				disc.Background = state.CanToggle ? state.IsOn == true ? Theme.HighlightBrush : Theme.RowHoverBackgroundBrush : Brushes.Transparent;
				glyph.Fill = state.IsOn == true ? state.CanToggle ? _onAccent : Accent : Theme.PrimaryTextBrush;
				Describe(error ?? action switch
				{
					ControlAction.Cast => "Win + K",
					ControlAction.Project => "Win + P",
					_ when state.IsOn == null => L("系统设置", "Settings"),
					_ => (state.IsOn == true ? L("已开启", "On") : L("已关闭", "Off")) + (state.CanToggle ? "" : L(" · 设置", " · Settings"))
				});
			}

			async Task Run(bool click)
			{
				if (!Active || !button.IsEnabled || system == null) return;
				button.IsEnabled = false;
				disc.Opacity = .55;
				bool? target = click && state.CanToggle ? !state.IsOn : null;
				bool open = click && target == null;
				Describe(target switch
				{
					true => L("正在开启…", "Turning on…"),
					false => L("正在关闭…", "Turning off…"),
					_ => open ? L("打开中…", "Opening…") : L("读取中…", "Checking…")
				});
				var result = state;
				bool launched = false;
				try
				{
					if (open) launched = await system.Open(action).ConfigureAwait(false);
					else result = await (target is bool enable ? system.Toggle(action, enable) : system.Read(action)).ConfigureAwait(false);
				}
				catch (Exception error)
				{
					AppLogger.Log($"Control center: {action} failed (0x{error.HResult:X8})");
					if (!open) result = default;
				}

				void Complete()
				{
					if (!Active) return;
					if (launched) { Dismiss(); return; }
					button.IsEnabled = true;
					disc.Opacity = 1;
					state = result;
					if (open) Display(L("无法打开", "Can't open"));
					else if (target.HasValue && target != state.IsOn)
						Display(state.CanToggle ? L("失败 · 重试", "Failed · Retry") : L("请前往设置", "Use settings"));
					else Display();
				}
				if (Dispatcher.CheckAccess()) Complete();
				else _ = Dispatcher.BeginInvoke((Action)Complete);
			}
			BindAction(button, name, () => _ = Run(true));
			if (system == null) Display();
			else refresh += () => _ = Run(false);
		}

		Add(ControlAction.MobileHotspot, GlimbarIcon.Hotspot, L("移动热点", "Mobile hotspot"));
		Add(ControlAction.AirplaneMode, GlimbarIcon.Airplane, L("飞行模式", "Airplane mode"));
		Add(ControlAction.EnergySaver, GlimbarIcon.BatterySaver, L("节能模式", "Energy saver"));
		Add(ControlAction.Cast, GlimbarIcon.Cast, L("投放", "Cast"));
		Add(ControlAction.Project, GlimbarIcon.Projector, L("投影", "Project"));
		Add(ControlAction.NearbySharing, GlimbarIcon.NearbySharing, L("就近共享", "Nearby sharing"));
		return refresh;
	}
}
