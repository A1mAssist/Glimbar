using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.Core.Protocol;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private StackPanel? _surfaceRow;
		private Grid? _customAccentRow;

		private void BuildAppearanceSettings()
		{
			var panel = GetOrCreatePanel("Appearance");
			var blur = BuildSliderRow(Labels.GlassBlur,
				Current.GlassBlur, 0, 100, value => Update(current => current with { GlassBlur = value }), "%");
			void RefreshBlur() => blur.Visibility = ThemePalette.UsesGlassBlur(Latest.Surface) || Latest.CustomTaskbar && Latest.TaskbarSurface == "glass"
				? Visibility.Visible : Visibility.Collapsed;
			RefreshBlur();
			panel.Loaded += (_, _) => RefreshBlur();

			var accentRow = BuildColorOptionRow(Labels.Accent, ThemePalette.AccentOptions, Current.Accent,
				choice => ResolveThemeColor(Current.Surface, choice, Current.AccentCustom), choice =>
				{
					Update(current => current with { Accent = choice });
					_customAccentRow!.Visibility = choice == ThemePalette.CustomAccentKey
						? Visibility.Visible : Visibility.Collapsed;
					RefreshSettingsWindow();
				});
			var motion = BuildOptionRow(Labels.Motion,
				[("fluid", "Fluid"), ("balanced", "Balanced"), ("saver", "Battery saver")], Current.Motion,
				choice => Update(current => current with { Motion = choice }), optionHelp: Labels.MotionOptionHelp);
			var speed = BuildOptionRow(Labels.AnimationSpeed,
				[("relaxed", "Relaxed"), ("normal", "Normal"), ("quick", "Quick")], Current.AnimationSpeed,
				choice => Update(current => current with { AnimationSpeed = choice }));
			_surfaceRow = BuildSurfaceRow(Current.Surface, Current.Accent, Current.AccentCustom, ChooseSurface);
			_customAccentRow = BuildCustomAccentRow(accentRow);

			panel.Children.Add(CreateSectionHeading("Surface and colour"));
			panel.Children.Add(BuildSettingsSection(_surfaceRow, blur, accentRow, _customAccentRow));
			panel.Children.Add(CreateSectionHeading("Motion"));
			panel.Children.Add(BuildSettingsSection(speed, motion));
			BuildAppearancePresets(panel);
		}

		// The wheel only appears for the custom swatch, and it never rebuilds the page while it is dragged.
		private Grid BuildCustomAccentRow(Grid accentRow)
		{
			var picker = new ColorWheelPicker(ThemePalette.NormalizeCustomAccent(Current.AccentCustom),
				_primaryTextBrush, _bodyFontFamily, hex =>
				{
					Update(current => current with { AccentCustom = hex });
					SetColorSwatch(accentRow, ThemePalette.CustomAccentKey,
						ResolveThemeColor(Current.Surface, ThemePalette.CustomAccentKey, hex));
				});
			var row = BuildSettingRow(Labels.AccentCustom, picker);
			row.Visibility = Current.Accent == ThemePalette.CustomAccentKey ? Visibility.Visible : Visibility.Collapsed;
			return row;
		}

		private void ChooseSurface(string choice)
		{
			bool needsConfirmation = SurfaceRollout.IsKnownSurface(choice) && !SurfaceRollout.IsKnownSurface(Latest.Surface);
			if (!needsConfirmation || ConfirmSeeThroughSurface())
			{
				SurfaceSafetyGuard.TrackChange(Latest, Latest with { Surface = choice });
				Update(current => current with { Surface = choice, Accent = ThemePalette.GetMatchingAccentKey(choice) ?? current.Accent });
			}
			RefreshSettingsWindow();
		}

		private void BuildMusicCardSettings()
		{
			var panel = GetOrCreatePanel("Appearance");
			panel.Children.Add(CreateSectionHeading("Music card"));
			_lyricStyleRow = BuildOptionRow(Labels.Background,
				[("album", "Album colours"), ("plain", "Plain")], LyricStyleCatalog.IsParticleStyle(Current.MusicBackground) ? "album" : "plain",
				choice => Update(current => current with { MusicBackground = choice }));
			bool animatePreviews = GetSettingsElementDurationMs(1.0) > 0.0;
			double previewSpeed = Math.Clamp((double)AnimationSpeed.GetMultiplier(Current.AnimationSpeed), 0.5, 2.0);
			Color previewAccent = GetBrushColor(_accentTextBrush);
			Color previewForeground = _themeForegroundColor;
			panel.Children.Add(BuildSettingsSection(_lyricStyleRow,
				BuildOptionRow(Labels.Visualizer,
					[("pixels", "Pixels"), ("bars", "Bars")], Current.Visualizer,
					choice => Update(current => current with { Visualizer = choice })),
				BuildOptionRow(Labels.VisualizerColor,
					[("theme", "Theme colour"), ("cover", "Cover colour")], Current.VisualizerColor,
					choice => Update(current => current with { VisualizerColor = choice })),
				BuildChoiceCardRow(Labels.ProgressBar,
					[("wave", "Wave"), ("pixels", "Pixels"), ("comet", "Comet"), ("shape", "Song shape"), ("simple", "Simple"), ("hearts", "Hearts")],
					LyricStyleCatalog.NormalizeStyle(Current.ProgressBar),
					choice => Update(current => current with { ProgressBar = choice }),
					key => new ChoiceProgressPreview(_choiceProgressAnimator, key, previewAccent, previewForeground, animatePreviews, previewSpeed),
					ProgressChoiceMetrics, Labels.ProgressBarOptionHelp)));
		}
}
