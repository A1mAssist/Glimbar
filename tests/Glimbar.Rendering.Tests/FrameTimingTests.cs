using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.App.Features.Diagnostics;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class FrameTimingTests
{
	[Fact]
	public void TurningDiagnosticsOffDiscardsSamplesButOtherPreferenceChangesDoNot()
	{
		var performance = new PerformanceDiagnosticsCoordinator([], new(), false,
			null!, null!, null!, null!, null!, null!, null!);
		Assert.Null(performance.FrameTimings);
		performance.SetFrameTimingsEnabled(true);
		var session = Assert.IsType<FrameTimingLog>(performance.FrameTimings);
		session.Record(new FrameTiming { RecordMs = 3, BudgetMs = 8 });
		performance.SetFrameTimingsEnabled(true);
		Assert.Same(session, performance.FrameTimings);
		performance.SetFrameTimingsEnabled(false);
		Assert.Null(performance.FrameTimings);
		performance.SetFrameTimingsEnabled(true);
		Assert.Null(performance.FrameTimings!.Snapshot());
	}

	[Fact]
	public void AdvancedSwitchDefaultsOffAndRoundTripsThroughTheExistingStore()
	{
		Exception? failure = null;
		Thread thread = new(() =>
		{
			try
			{
				var settings = AppSettings.ParseStoredJson("{}")!;
				Assert.False(settings.PerformanceDiagnostics);
				using var services = new WindowServiceComposition();
				var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false)
				{
					SaveFrameTimings = () => true
				};
				var service = services.Settings;
				service.PendingSettingsTarget = ("Advanced", "");
				var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
				var controls = Children(root).ToArray();
				var toggle = Assert.Single(controls.OfType<ToggleSwitch>(),
					x => AutomationProperties.GetName(x) == GlimbarLocalization.Translate("Performance diagnostics"));
				var export = Assert.Single(controls.OfType<Button>(),
					x => x.Content as string == GlimbarLocalization.Translate("Export timings"));
				Assert.False(export.IsEnabled);
				toggle.IsChecked = true;
				Assert.True(export.IsEnabled);
				var json = JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings);
				Assert.True(AppSettings.ParseStoredJson(json)!.PerformanceDiagnostics);
				Assert.Contains(service.FindSettings(service.BuildSettingsIndex(settings, context), "P99", default).Rows,
					x => x.Page == "Advanced");
				toggle.IsChecked = false;
				Assert.False(settings.PerformanceDiagnostics);
				Assert.False(export.IsEnabled);
			}
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(15000));
		Assert.Null(failure);

		static IEnumerable<DependencyObject> Children(DependencyObject root)
		{
			foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
			{
				yield return child;
				foreach (var nested in Children(child)) yield return nested;
			}
		}
	}

	[Fact]
	public void ExportUsesNearestRankAndContainsOnlyTimingFieldsAndFixedCategories()
	{
		var timings = new FrameTimingLog();
		var directory = Directory.CreateTempSubdirectory();
		try
		{
			Assert.False(timings.Save(directory.FullName));
			Assert.Empty(directory.GetFiles());
			for (int i = 1; i <= 100; i++)
				timings.Record(new FrameTiming(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, i, 153,
					i <= 50 ? IslandTransition.Opening : IslandTransition.Closing, i > 90));
			Assert.True(timings.Save(directory.FullName));
			using var data = JsonDocument.Parse(File.ReadAllText(Assert.Single(directory.GetFiles()).FullName));
			var report = data.RootElement;
			Assert.Equal(150, report.GetProperty("FrameMs").GetProperty("P95").GetDouble());
			Assert.Equal(154, report.GetProperty("FrameMs").GetProperty("P99").GetDouble());
			Assert.Equal(153, report.GetProperty("InputToPresentMs").GetProperty("P99").GetDouble());
			Assert.Equal(50, report.GetProperty("OpeningMs").GetProperty("Count").GetInt32());
			Assert.Equal(10, report.GetProperty("ChristmasMs").GetProperty("Count").GetInt32());
			var slow = report.GetProperty("SlowFrames");
			Assert.Equal(2, slow.GetArrayLength());
			Assert.Equal("Closing", slow[0].GetProperty("Transition").GetString());
			Assert.Equal(99, slow[0].GetProperty("PresentMs").GetDouble());
			foreach (var field in slow[0].EnumerateObject())
				Assert.True(field.Name is "Transition" or "Christmas" ||
					(field.Name.EndsWith("Ms", StringComparison.Ordinal) && field.Value.ValueKind == JsonValueKind.Number));
		}
		finally { directory.Delete(true); }
	}

	[Fact]
	public void RepeatedWrapsKeepTheLatestSamplesInPresentationOrder()
	{
		var timings = new FrameTimingLog();
		for (int i = -750; i <= 600; i++)
			timings.Record(new FrameTiming { RecordMs = i < 1 ? 9999 : i, BudgetMs = 596 });
		var report = timings.Snapshot()!;
		Assert.Equal(new FramePercentiles(600, 570, 594), report.FrameMs);
		Assert.Null(report.OpeningMs);
		Assert.Equal([597d, 598d, 599d, 600d], report.SlowFrames.Select(f => f.RecordMs));
	}
}
