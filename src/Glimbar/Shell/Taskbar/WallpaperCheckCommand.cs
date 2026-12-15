using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal static class WallpaperCheckCommand
{
	public const string CommandLineSwitch = "--wallpaper-check";

	private const double WarmupSeconds = 3.0;

	private const double RestDurationSeconds = 4.0;

	public static int RunWallpaperCheck(string[] args)
	{
		string videoPath = args[1];
		string reportPath = args[2];
		double durationSeconds = args.Length > 3 && double.TryParse(args[3], CultureInfo.InvariantCulture, out var duration)
			? duration : 20.0;
		var options = args.Skip(4);
		bool copyFrames = options.Contains("copy");
		bool testRest = options.Contains("rest");
		string? startOption = options.FirstOrDefault(option => option.StartsWith("at=", StringComparison.Ordinal));
		double.TryParse(startOption?[3..], CultureInfo.InvariantCulture, out double startSeconds);
		var trace = new ConcurrentQueue<string>();
		var clock = Stopwatch.StartNew();
		void Log(string message) => trace.Enqueue($"{clock.Elapsed.TotalSeconds:0.000} {message}");
		IReadOnlyList<ScreenRect> screens = OverlayWindowLocator.GetScreens();
		ScreenRect virtualBounds = OverlayWindowLocator.GetVirtualBounds(screens);
		Log("video " + videoPath + "; screens " + string.Join(", ", screens.Select(screen =>
			$"{screen.Width}x{screen.Height}@{screen.Left},{screen.Top}")));
		nint windowHandle = Win32NativeApi.CreateWindowEx(2097280u, "Static", "Glimbar wallpaper check", 2147483648u, virtualBounds.Left, virtualBounds.Top, virtualBounds.Width, virtualBounds.Height, 0, 0, Win32NativeApi.GetModuleHandle(null), 0);
		if (windowHandle == 0)
		{
			Log("no window");
			File.WriteAllLines(reportPath, trace);
			return 2;
		}
		var previousSink = LiveWallpaperPlayer.DiagnosticSink;
		try
		{
			LiveWallpaperPlayer.DiagnosticSink = Log;
			int result = RunPlaybackCheck(videoPath, reportPath, durationSeconds, copyFrames, testRest, startSeconds, windowHandle, virtualBounds, screens, Log, clock);
			using Process process = Process.GetCurrentProcess();
			Log($"after letting it go: private {process.PrivateMemorySize64 / 1048576.0:0} MB, working set {process.WorkingSet64 / 1048576.0:0} MB, graphics {LiveWallpaperPlayer.DescribeAdapterMemory()}");
			Thread.Sleep(3000);
			Log("3 s later: graphics " + LiveWallpaperPlayer.DescribeAdapterMemory());
			return result;
		}
		catch (Exception exception)
		{
			Log("failed: " + exception.GetType().Name + ": " + exception.Message);
			return 3;
		}
		finally
		{
			LiveWallpaperPlayer.DiagnosticSink = previousSink;
			Win32NativeApi.DestroyWindow(windowHandle);
			File.WriteAllLines(reportPath, trace);
		}
	}

	private static int RunPlaybackCheck(string videoPath, string reportPath, double durationSeconds, bool copyFrames,
		bool testRest, double startSeconds, nint windowHandle, ScreenRect virtualBounds,
		IReadOnlyList<ScreenRect> screens, Action<string> log, Stopwatch clock)
	{
		double restAtSeconds = (testRest ? Math.Max(5.0, durationSeconds / 2.0 - 2.0) : double.MaxValue);
		double resumeAtSeconds = double.MaxValue;
		bool loggedRestMemory = false;
		bool receivedFrameAfterWake = false;
		double resumeTimeMs = -1.0;
		long framesAtResume = 0L;
		using var frameReady = new AutoResetEvent(initialState: false);
		using (LiveWallpaperPlayer player = LiveWallpaperPlayer.Start(videoPath, windowHandle, virtualBounds, screens, startSeconds, () => frameReady.Set()))
		{
			log($"frames kept as {(player.IsNv12Output() ? "NV12" : "BGRA")}; the chip's NV12 support: {player.Nv12FormatSupport}; decoder {(player.UsesHardwareDecoder() ? "fed by hand (never started over)" : "inside Windows' reader (started over at each loop)")}");
			foreach (string formatDescription in player.DescribeVideoFormats())
			{
				log(formatDescription);
			}
			player.ResumePresentation();
			using Process currentProcess = Process.GetCurrentProcess();
			TimeSpan cpuTimeAtStart = default;
			double cpuSampleStartSeconds = 0.0;
			bool hasFrame = false;
			using var snapshot = copyFrames ? new SKBitmap(640, 360, SKColorType.Bgra8888, SKAlphaType.Opaque) : null;
			long nextCopyMs = 0L;
			int copiesMade = 0;
			int copiesRefused = 0;
			Stopwatch copyClock = Stopwatch.StartNew();
			double nextReportSeconds = 0.0;
			double previousPosition = 0.0;
			double lastFrameTimeMs = 0.0;
			double longestGapMs = 0.0;
			long lastFrameCount = -1L;
			long reportedFrames = 0L;
			long reportedDrops = 0L;
			while (clock.Elapsed.TotalSeconds < durationSeconds && player.LastError == null)
			{
				frameReady.WaitOne(hasFrame ? 3 : 50);
				NativeMessage nativeMessage;
				while (Win32NativeApi.PeekMessage(out nativeMessage, 0, 0u, 0u, 1u))
				{
					Win32NativeApi.TranslateMessage(ref nativeMessage);
					Win32NativeApi.DispatchMessage(ref nativeMessage);
				}
				player.CheckReaderError();
				if (player.HasPresentedFrame && !hasFrame)
				{
					hasFrame = true;
					log("first frame in the compositor's surface");
				}
				if (hasFrame && clock.Elapsed.TotalSeconds >= restAtSeconds)
				{
					restAtSeconds = double.MaxValue;
					currentProcess.Refresh();
					log($"before resting: private {(double)currentProcess.PrivateMemorySize64 / 1048576.0:0} MB, working set {(double)currentProcess.WorkingSet64 / 1048576.0:0} MB, position {player.GetPlaybackSeconds():0.00} s");
					player.LogMemoryUsage("before resting");
					player.PausePresentation();
					long suspendStarted = Stopwatch.GetTimestamp();
					player.SuspendDecoder();
					using var probe = new SKBitmap(64, 36, SKColorType.Bgra8888, SKAlphaType.Opaque);
					bool copied = TryCopyFrame(player, screens[0], probe);
					log($"rested in {Stopwatch.GetElapsedTime(suspendStarted).TotalMilliseconds:0} ms (resting {player.IsSuspended()}, still has a picture {player.HasPresentedFrame}, copy refused {!copied})");
					resumeAtSeconds = clock.Elapsed.TotalSeconds + RestDurationSeconds;
				}
				if (!loggedRestMemory && resumeAtSeconds < double.MaxValue && clock.Elapsed.TotalSeconds >= resumeAtSeconds - 1.0)
				{
					loggedRestMemory = true;
					System.GC.Collect();
					currentProcess.Refresh();
					log($"resting: private {(double)currentProcess.PrivateMemorySize64 / 1048576.0:0} MB, working set {(double)currentProcess.WorkingSet64 / 1048576.0:0} MB, position {player.GetPlaybackSeconds():0.00} s");
					player.LogMemoryUsage("resting");
				}
				if (clock.Elapsed.TotalSeconds >= resumeAtSeconds)
				{
					resumeAtSeconds = double.MaxValue;
					framesAtResume = player.PresentationStatistics.Rendered;
					long resumeStarted = Stopwatch.GetTimestamp();
					bool decoderResumed = player.TryResumeDecoder();
					player.ResumePresentation();
					log($"woke: {decoderResumed} in {Stopwatch.GetElapsedTime(resumeStarted).TotalMilliseconds:0} ms, position {player.GetPlaybackSeconds():0.00} s");
					resumeTimeMs = clock.Elapsed.TotalMilliseconds;
					lastFrameCount = -1L;
				}
				if (resumeTimeMs >= 0.0 && player.PresentationStatistics.Rendered > framesAtResume)
				{
					receivedFrameAfterWake = true;
					log($"first new frame after waking: {clock.Elapsed.TotalMilliseconds - resumeTimeMs:0} ms after Wake returned");
					resumeTimeMs = -1.0;
				}
				if (snapshot != null && hasFrame && copyClock.ElapsedMilliseconds >= nextCopyMs)
				{
					nextCopyMs = copyClock.ElapsedMilliseconds + 83;
					if (TryCopyFrame(player, screens[0], snapshot))
					{
						copiesMade++;
						if (copiesMade == 30)
						{
							SaveFrame(snapshot, Path.ChangeExtension(reportPath, ".copy.png"));
						}
					}
					else
					{
						copiesRefused++;
					}
				}
				if (hasFrame)
				{
					long frameCount = player.PresentationStatistics.Rendered;
					double elapsedMs = clock.Elapsed.TotalMilliseconds;
					if (frameCount != lastFrameCount)
					{
						if (lastFrameCount >= 0 && clock.Elapsed.TotalSeconds > WarmupSeconds)
						{
							longestGapMs = Math.Max(longestGapMs, elapsedMs - lastFrameTimeMs);
						}
						lastFrameCount = frameCount;
						lastFrameTimeMs = elapsedMs;
					}
				}
				if (hasFrame && clock.Elapsed.TotalSeconds >= nextReportSeconds)
				{
					nextReportSeconds = clock.Elapsed.TotalSeconds + 1.0;
					var (rendered, dropped, jitter) = player.PresentationStatistics;
					double positionSeconds = player.GetPlaybackSeconds();
					bool looped = positionSeconds < previousPosition;
					log($"frames: {rendered - reportedFrames} shown, {dropped - reportedDrops} dropped in the last second, jitter {jitter:0.0}, at {positionSeconds:0.00} s{(looped ? " (looped)" : "")}");
					previousPosition = positionSeconds;
					reportedDrops = dropped;
					reportedFrames = rendered;
				}
				if (cpuSampleStartSeconds == 0.0 && clock.Elapsed.TotalSeconds >= WarmupSeconds)
				{
					currentProcess.Refresh();
					cpuTimeAtStart = currentProcess.TotalProcessorTime;
					cpuSampleStartSeconds = clock.Elapsed.TotalSeconds;
				}
			}
			currentProcess.Refresh();
			string? playbackError = player.LastError;
			if (playbackError != null)
			{
				log("failed: " + playbackError);
			}
			if (cpuSampleStartSeconds > 0.0)
			{
				double sampleDurationSeconds = clock.Elapsed.TotalSeconds - cpuSampleStartSeconds;
				log($"playing {sampleDurationSeconds:0.0} s: CPU {(currentProcess.TotalProcessorTime - cpuTimeAtStart).TotalSeconds / sampleDurationSeconds * 100.0:0.00} % of one core, private {(double)currentProcess.PrivateMemorySize64 / 1048576.0:0} MB, working set {(double)currentProcess.WorkingSet64 / 1048576.0:0} MB, position {player.GetPlaybackSeconds():0.0} s");
			}
			log($"longest time without a new frame: {longestGapMs:0} ms as seen from here, {player.PresentationStatistics.Jitter:0.0} ms between two presents as the player timed them (one frame at 60 a second is 17 ms, at 30 a second 33 ms); the decoder took up to {player.GetMaxLoopSeekMilliseconds():0} ms to start the video over");
			if (snapshot != null)
			{
				log($"small copies for the widgets' glass: {copiesMade} made, {copiesRefused} refused");
				if (copiesMade > 0)
				{
					SaveFrame(snapshot, Path.ChangeExtension(reportPath, ".png"));
				}
			}
			string? failure = GetFailure(playbackError, hasFrame, copyFrames && copiesMade == 0, testRest && !receivedFrameAfterWake);
			log("result: " + (failure ?? "plays"));
			return failure == null ? 0 : 1;
		}
	}

	internal static string? GetFailure(string? playbackError, bool hasFrame, bool missingCopy, bool missingWakeFrame)
	{
		if (playbackError != null) return "playback failed";
		if (!hasFrame) return "no frame";
		if (missingCopy) return "no frame copied";
		if (missingWakeFrame) return "no frame after waking";
		return null;
	}

	private static bool TryCopyFrame(LiveWallpaperPlayer player, ScreenRect screen, SKBitmap bitmap) =>
		player.TryCopyScreenFrame(screen, bitmap.Width, bitmap.Height, bitmap.GetPixels(), bitmap.RowBytes);

	private static void SaveFrame(SKBitmap frame, string path)
	{
		using SKData png = frame.Encode(SKEncodedImageFormat.Png, 100);
		File.WriteAllBytes(path, png.ToArray());
	}
}
