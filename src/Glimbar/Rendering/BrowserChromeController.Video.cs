using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Rendering;

internal sealed partial class BrowserChromeController
{
	private const int ProbeIntervalMs = 15_000;
	private const int MinimumSampleFrames = 60;
	private const double DroppedFrameThreshold = 0.05;
	private const string PlaybackTimeScript = "(function(){var v=document.querySelector('video');return v?Math.floor(v.currentTime):0;})()";
	private const string PictureInPictureScript = "(function(){var v=[...document.querySelectorAll('video')].sort((a,b)=>b.clientWidth*b.clientHeight-a.clientWidth*a.clientHeight)[0];if(!v)return 'none';if(document.pictureInPictureElement){document.exitPictureInPicture();return 'out';}v.requestPictureInPicture().then(()=>{},e=>console.log(e));return 'in';})()";
	private const string VideoProbeScript = "(function(){var v=[...document.querySelectorAll('video')].sort((a,b)=>b.clientWidth*b.clientHeight-a.clientWidth*a.clientHeight)[0];if(!v||v.paused||!v.getVideoPlaybackQuality)return null;var q=v.getVideoPlaybackQuality();return {total:q.totalVideoFrames,dropped:q.droppedVideoFrames,w:v.videoWidth,h:v.videoHeight};})()";

	private (int Width, int Height)? _sizeBeforeVideo;
	private Timer? _videoProbe;
	private long _lastFrameCount = -1;
	private long _lastDroppedCount;

	private async Task ToggleVideoOnlyAsync()
	{
		var page = _mainPage;
		if (page == null || _window == null) return;
		try
		{
			var source = new Uri(page.Source);
			int seconds = await ReadPlaybackSecondsAsync(page);
			if (page != _mainPage || _window == null) return;
			string? url = GetVideoNavigation(source, seconds);
			if (url != null)
			{
				page.Navigate(url);
				if (source.Host.Equals(PlayerHost, StringComparison.OrdinalIgnoreCase))
				{
					if (_sizeBeforeVideo is { } saved)
					{
						ResizeDrawer(saved.Width, saved.Height);
						_sizeBeforeVideo = null;
					}
					return;
				}
				_sizeBeforeVideo ??= (_window.Width, _window.Height);
				int width = (int)Math.Round(480 * DpiScale);
				ResizeDrawer(width, (int)Math.Round(width * 9.0 / 16 + (ToolbarHeight + PageInset) * DpiScale));
			}
			else if ((await page.ExecuteScriptAsync(PictureInPictureScript)).Contains("none") && page == _mainPage)
			{
				_address = GlimbarLocalization.Translate("No video on this page.");
				RenderChromeFrame();
			}
		}
		catch (Exception ex)
		{
			AppLogger.Log("Video only: " + ex.Message);
		}
	}

	internal static string? GetVideoNavigation(Uri source, int seconds)
	{
		var query = HttpUtility.ParseQueryString(source.Query);
		if (source.Host.Equals(PlayerHost, StringComparison.OrdinalIgnoreCase))
		{
			return $"https://www.youtube.com/watch?v={query["v"] ?? ""}&t={query["t"] ?? "0"}s";
		}
		if (!source.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase)) return null;
		const string shorts = "/shorts/";
		string? videoId = source.AbsolutePath switch
		{
			"/watch" => query["v"],
			var path when path.StartsWith(shorts, StringComparison.Ordinal) => path[shorts.Length..],
			_ => null
		};
		return string.IsNullOrEmpty(videoId) ? null : $"https://{PlayerHost}/video.html?v={Uri.EscapeDataString(videoId)}&t={seconds}";
	}

	private static async Task<int> ReadPlaybackSecondsAsync(CoreWebView2 page)
	{
		try
		{
			string value = await page.ExecuteScriptAsync(PlaybackTimeScript);
			return int.TryParse(value, out int seconds) ? Math.Max(0, seconds) : 0;
		}
		catch (Exception)
		{
			return 0;
		}
	}

	private void StartVideoProbe(WebViewSession session)
	{
		StopVideoProbe();
		_videoProbe = new Timer(_ => UiDispatcher.Post(Probe), null, ProbeIntervalMs, ProbeIntervalMs);

		void Probe()
		{
			if (!session.IsClosed) _ = ProbeVideoAsync(session);
		}
	}

	private void StopVideoProbe()
	{
		_videoProbe?.Dispose();
		_videoProbe = null;
		_lastFrameCount = -1;
	}

	private async Task ProbeVideoAsync(WebViewSession session)
	{
		if (_mainPage == null || !_isVisible)
		{
			_lastFrameCount = -1;
			return;
		}
		try
		{
			string result = await _mainPage.ExecuteScriptAsync(VideoProbeScript);
			if (session.IsClosed) return;
			if (string.IsNullOrEmpty(result) || result == "null")
			{
				_lastFrameCount = -1;
				return;
			}
			using var probe = JsonDocument.Parse(result);
			var video = probe.RootElement;
			long total = video.GetProperty("total").GetInt64();
			long dropped = video.GetProperty("dropped").GetInt64();
			long frames = total - _lastFrameCount;
			long lost = dropped - _lastDroppedCount;
			if (_lastFrameCount >= 0 && frames >= MinimumSampleFrames && lost >= frames * DroppedFrameThreshold)
			{
				int width = video.GetProperty("w").GetInt32();
				int height = video.GetProperty("h").GetInt32();
				AppLogger.Log(FormattableString.Invariant($"Web player video: dropped {lost} of {frames} frames in {ProbeIntervalMs / 1000} s ({width}x{height}, {_pageHost}, drawer {_window?.Width ?? 0}x{_window?.Height ?? 0})"));
			}
			_lastFrameCount = total;
			_lastDroppedCount = dropped;
		}
		catch (Exception ex)
		{
			if (session.IsClosed) return;
			_lastFrameCount = -1;
			AppLogger.Log("Web player video probe: " + ex.Message);
		}
	}
}
