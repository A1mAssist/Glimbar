using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Protocol;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;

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
			blur.Visibility = ThemePalette.UsesGlassBlur(Current.Surface) ? Visibility.Visible : Visibility.Collapsed;

			var gap = BuildSliderRow(Labels.DistanceFromTop,
				Current.TopGap, AppSettings.MinTopGap, AppSettings.MaxTopGap, value => Update(current => current with { TopGap = value }), " px");
			SetElementEnabled(gap, Current.Shape != IslandShape.Notch);
			var pet = BuildChoiceCardRow(Labels.Pet,
				IdleFaceCatalog.PetKeys.Select(entry => (entry.Key, PetCatalog.Get(entry.Kind).DisplayName)).ToArray(),
				IdleFaceCatalog.FormatPetKind(IdleFaceCatalog.ParsePetKind(Current.IdlePet)),
				choice => Update(current => current with { IdlePet = choice }),
				key => new ChoicePetPreview(IdleFaceCatalog.ParsePetKind(key), _themeForegroundColor, _themeBackgroundColor),
				PetChoiceMetrics);
			var petColor = BuildColorOptionRow(Labels.PetColor,
				PetCatalog.ColorOptions.Select(option => (option.Key, option.Label)).ToArray(),
				PetCatalog.NormalizeColorKey(Current.IdlePetColor), ResolvePetColor,
				choice => Update(current => current with { IdlePetColor = choice }));
			var petName = BuildTextFieldRow(Labels.PetName, Current.IdlePetName,
				value => Update(current => current with { IdlePetName = value }), 200,
				normalize: PetCatalog.NormalizeName);
			bool petEnabled = IdleFaceCatalog.ParseFaceKind(Current.IdleShows) == IdleFaceKind.Pet;
			TextBlock petNote = AddRowNote(pet, "Choose “A pet” under When resting, show to use these pet settings.", !petEnabled);
			void SetPetRowsEnabled(bool enabled)
			{
				SetElementEnabled(pet, enabled);
				SetElementEnabled(petColor, enabled);
				SetElementEnabled(petName, enabled);
				petNote.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
			}
			SetPetRowsEnabled(petEnabled);

			var accentRow = BuildColorOptionRow(Labels.Accent, ThemePalette.AccentOptions, Current.Accent,
				choice => ResolveThemeColor(Current.Surface, choice, Current.AccentCustom), choice =>
				{
					Update(current => current with { Accent = choice });
					_customAccentRow!.Visibility = choice == ThemePalette.CustomAccentKey
						? Visibility.Visible : Visibility.Collapsed;
					RefreshSettingsWindow();
				});
			var shape = BuildOptionRow(Labels.Shape,
				[("Island", "Island"), ("Notch", "Notch")], Current.Shape.ToString(), choice =>
				{
					var shape = Enum.Parse<IslandShape>(choice);
					Update(current => current with { Shape = shape });
					SetElementEnabled(gap, shape != IslandShape.Notch);
				}, optionHelp: Labels.ShapeOptionHelp);
			var restingFace = BuildRestingFaceSelector(choice =>
			{
				Update(current => current with { IdleShows = choice });
				SetPetRowsEnabled(IdleFaceCatalog.ParseFaceKind(choice) == IdleFaceKind.Pet);
			});
			var size = BuildSliderRow(Labels.Size, Current.Size, AppSettings.MinSize, AppSettings.MaxSize,
				value => Update(current => current with { Size = value }), "%");
			var openSize = BuildSliderRow(Labels.OpenSize,
				Current.OpenSize, AppSettings.MinOpenSize, AppSettings.MaxOpenSize,
				value => Update(current => current with { OpenSize = value }), "%");
			var motion = BuildOptionRow(Labels.Motion,
				[("fluid", "Fluid"), ("balanced", "Balanced"), ("saver", "Battery saver")], Current.Motion,
				choice => Update(current => current with { Motion = choice }), optionHelp: Labels.MotionOptionHelp);
			var oledPixelShift = BuildToggleRow(Labels.OledPixelShift,
				Current.OledPixelShift, Toggle((state, enabled) => state with { OledPixelShift = enabled }));
			var visualizer = BuildOptionRow(Labels.Visualizer,
				[("pixels", "Pixels"), ("bars", "Bars")], Current.Visualizer,
				choice => Update(current => current with { Visualizer = choice }));
			var visualizerColor = BuildOptionRow(Labels.VisualizerColor,
				[("theme", "Theme colour"), ("cover", "Cover colour")], Current.VisualizerColor,
				choice => Update(current => current with { VisualizerColor = choice }));
			var corners = BuildSliderRow(Labels.Corners,
				Current.CornerRoundness, 0, 100, value => Update(current => current with { CornerRoundness = value }), "%");
			_surfaceRow = BuildSurfaceRow(Current.Surface, Current.Accent, Current.AccentCustom, ChooseSurface);
			_customAccentRow = BuildCustomAccentRow(accentRow);

			panel.Children.Add(CreateSectionHeading("Shape and size"));
			panel.Children.Add(BuildSettingsSection(shape, gap, restingFace, pet, petColor, petName, size, openSize, corners));
			panel.Children.Add(CreateSectionHeading("Motion and visualizer"));
			panel.Children.Add(BuildSettingsSection(motion, oledPixelShift, visualizer, visualizerColor));
			panel.Children.Add(CreateSectionHeading("Surface and colour"));
			panel.Children.Add(BuildSettingsSection(_surfaceRow, blur, accentRow, _customAccentRow));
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

		private Grid BuildRestingFaceSelector(Action<string> onChanged) => BuildComboBoxRow(Labels.RestingFace,
			[
				("empty", GlimbarLocalization.Translate("Nothing, just the island")),
				("time", GlimbarLocalization.Translate("Time")),
				("date", GlimbarLocalization.Translate("Date")),
				("weather", GlimbarLocalization.Translate("Weather")),
				("timeweather", GlimbarLocalization.Translate("Time and weather")),
				("battery", GlimbarLocalization.Translate("Battery")),
				("computer", GlimbarLocalization.Translate("CPU and temperature")),
				("event", GlimbarLocalization.Translate("Next event")),
				("pet", GlimbarLocalization.Translate("A pet"))
			], IdleFaceCatalog.FormatFaceKind(IdleFaceCatalog.ParseFaceKind(Current.IdleShows)), choice =>
			{
				onChanged(choice);
			});

		private Color ResolvePetColor(string key)
		{
			PetColorPalette palette = PetCatalog.GetColor(key);
			if (palette.Coat is not int coat)
				return _themeForegroundColor;
			return Color.FromRgb((byte)(coat >> 16), (byte)(coat >> 8), (byte)coat);
		}

		private void ChooseSurface(string choice)
		{
			bool needsConfirmation = SurfaceRollout.IsKnownSurface(choice) && !SurfaceRollout.IsKnownSurface(Latest.Surface);
			if (!needsConfirmation || ShowBlockingMessageDialog("See-through surface",
				"See-through surfaces read the screen behind the island and use more graphics memory. On a PC with limited resources this can make Glimbar close. Use it anyway?", "Use it", "Cancel"))
			{
				SurfaceSafetyGuard.RecordFailure(choice);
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
				BuildChoiceCardRow(Labels.ProgressBar,
					[("wave", "Wave"), ("pixels", "Pixels"), ("comet", "Comet"), ("shape", "Song shape"), ("simple", "Simple"), ("hearts", "Hearts")],
					LyricStyleCatalog.NormalizeStyle(Current.ProgressBar),
					choice => Update(current => current with { ProgressBar = choice }),
					key => new ChoiceProgressPreview(_choiceProgressAnimator, key, previewAccent, previewForeground, animatePreviews, previewSpeed),
					ProgressChoiceMetrics, Labels.ProgressBarOptionHelp)));
		}
}
