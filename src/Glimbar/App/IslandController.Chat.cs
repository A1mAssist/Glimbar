using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Widgets;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private ChatDrawerWidget ChatDrawerWidget => _chatDrawer ?? (_chatDrawer = CreateChatDrawer());

	private ChatDrawerWidget CreateChatDrawer()
	{
		ChatDrawerWidget drawer = new ChatDrawerWidget(() => new ChatView(_stream.ChatLog, _stream.TwitchSource, _stream.YouTubeSource));
		drawer.SetAppearance(_chatAppearance);
		drawer.SetInitialBounds(_bounds);
		drawer.Closed += InvalidateIsland;
		drawer.BoundsChanged += (NativeRect rect) =>
		{
			string boundsText = $"{rect.Left},{rect.Top},{rect.Width},{rect.Height}";
			_pendingSettingsUpdates.Enqueue(current => current with { ChatBounds = boundsText });
			InvalidateIsland();
		};
		return drawer;
	}

	private static bool HasChatCredentials(AppSettings settings) =>
		!string.IsNullOrWhiteSpace(settings.ChatTwitch) || !string.IsNullOrWhiteSpace(settings.ChatYouTube);

	private static bool IsChatEnabled(AppSettings settings) => settings.ChatOverlay && HasChatCredentials(settings);

	private static bool HasTextChanged(string previous, string current)
	{
		if (current.Trim().Length > 0)
		{
			return !string.Equals(previous.Trim(), current.Trim(), StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private ChatStatusLines _chatStatus;

	internal struct ChatStatusLines
	{
		private (ChatSource Twitch, ChatSource YouTube, string Language) _key;
		private IReadOnlyList<string>? _lines;

		internal IReadOnlyList<string> Resolve(ChatSource twitch, ChatSource youtube)
		{
			var key = (twitch, youtube, GlimbarLocalization.CurrentLanguage.Code);
			if (_lines is not null && _key == key) return _lines;
			string first = TwitchChatReader.FormatSourceStatus(twitch);
			string second = TwitchChatReader.FormatSourceStatus(youtube);
			_key = key;
			return _lines = first.Length == 0 ? (second.Length == 0 ? [] : [second])
				: second.Length == 0 ? [first] : [first, second];
		}
	}

	private ChatPanelState GetChatPanelState()
	{
		bool enabled = IsChatEnabled(_settings);
		return new ChatPanelState(enabled, _chatDrawer?.IsOpen() ?? false,
			enabled ? _chatStatus.Resolve(_stream.TwitchSource, _stream.YouTubeSource) : []);
	}

	private void ToggleChatEnabled()
	{
		_pendingSettingsUpdates.Enqueue(current => current with { ChatOverlay = !current.ChatOverlay });
		InvalidateIsland();
	}

	private TwitchChatReader CreateChatReader()
	{
		var reader = new TwitchChatReader();
		reader.ChatChanged += () => _chatDrawer?.RequestRender();
		reader.MessageReceived += HandleChatMessage;
		return reader;
	}

	private void ApplyChatSettings(AppSettings settings, AppSettings? previous)
	{
		bool chatEnabled = IsChatEnabled(settings);
		if (chatEnabled && (previous is null || !IsChatEnabled(previous) || previous.ChatTwitch != settings.ChatTwitch || previous.ChatYouTube != settings.ChatYouTube))
			_stream.ConfigureChannels(settings.ChatTwitch, settings.ChatYouTube);
		else if (!chatEnabled && previous is not null && IsChatEnabled(previous))
		{
			_chatReader?.ConfigureChannels("", "");
			Interlocked.Exchange(ref _message, null);
		}
		_chatAppearance = new ChatAppearance(ParseChatColour(settings.ChatBackground, ChatAppearance.Default.Background), (byte)Math.Round((double)Math.Clamp(settings.ChatOpacity, 0, 100) * 2.55), ParseChatColour(settings.ChatTextColor, ChatAppearance.Default.Text), Math.Clamp(settings.ChatTextSize, 10, 28), ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom).Accent, ComputeRevealWidth(_settings, 0.6f));
		_bounds = ParseChatBounds(settings.ChatBounds);
		ChatDrawerWidget? drawer = _chatDrawer;
		if (drawer != null)
		{
			drawer.SetAppearance(_chatAppearance);
			drawer.SetInitialBounds(_bounds);
			if (previous is not null && IsChatEnabled(previous) && !chatEnabled && drawer.IsOpen())
			{
				drawer.Close();
			}
		}
		if (previous is not null && chatEnabled && (!IsChatEnabled(previous) || HasTextChanged(previous.ChatTwitch, settings.ChatTwitch) || HasTextChanged(previous.ChatYouTube, settings.ChatYouTube)))
		{
			ChatDrawerWidget? currentDrawer = _chatDrawer;
			if (currentDrawer == null || !currentDrawer.IsOpen())
			{
				ChatDrawerWidget.Open(IslandWindow.GetCompactScreenBounds());
			}
		}
	}

	private void ShowChatDrawer()
	{
		ChatDrawerWidget.Toggle(IslandWindow.GetCompactScreenBounds());
	}

	private void HandleChatMessage(ChatMessage message)
	{
		if (_settings.ChatPopups && (IsChatEnabled(_settings) || DemoMode != null))
		{
			ChatDrawerWidget? drawer = _chatDrawer;
			if (drawer == null || !drawer.IsOpen())
			{
				Interlocked.Exchange(ref _message, message);
				InvalidateIsland();
			}
		}
	}

	private void TickChatOverlay(double nowSeconds)
	{
		bool chatEnabled = IsChatEnabled(_settings);
		foreach (IslandWindow item in _islandWindows)
		{
			item.Renderer.IsChatDrawerOpen = _chatDrawer?.IsOpen() ?? false;
			item.Renderer.ChatEnabled = chatEnabled;
		}
		if (Volatile.Read(in _message) is null)
		{
			return;
		}
		bool otherHudVisible = _hudVisibleUntil > nowSeconds && (_hudKind != HudKind.Notification || !ReferenceEquals(CurrentHudNotification, _notification));
		double deferUntil = Math.Max(_chatOverlayUntil, otherHudVisible ? _hudVisibleUntil : 0.0);
		if (nowSeconds < deferUntil)
		{
			if (Interlocked.Exchange(ref _chatRefreshQueued, 1) == 0)
			{
				Task.Delay(TimeSpan.FromSeconds(deferUntil - nowSeconds + 0.05)).ContinueWith(delegate
				{
					Volatile.Write(ref _chatRefreshQueued, 0);
					InvalidateIsland();
				});
			}
			return;
		}
		ChatMessage? message = Interlocked.Exchange(ref _message, null);
		if (message is not null)
		{
			ChatDrawerWidget? drawer = _chatDrawer;
			if (drawer == null || !drawer.IsOpen())
			{
				_chatOverlayUntil = nowSeconds + 2.5;
				string platformName = ((message.Platform == ChatPlatform.Twitch) ? "Twitch" : "YouTube");
				string messageBody = ((message.Amount.Length > 0) ? (message.Amount + " · " + message.Text) : message.Text);
				EnqueueHudNotice(_notification = new NotificationItem(0u, platformName, "", message.Author, messageBody, GetChatPlatformIcon(message.Platform), NoticeGlyph.Message, null, "", ""), ShowChatDrawer);
				ShowHud(HudKind.Notification, 4f, "");
			}
		}
	}

	private static SKImage GetChatPlatformIcon(ChatPlatform platform)
	{
		if (s_chatImages.TryGetValue(platform, out SKImage? value))
		{
			return value;
		}
		using SKSurface sKSurface = SKSurface.Create(new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul));
		sKSurface.Canvas.Clear(SKColors.Transparent);
		ChatDrawerWidget.DrawPlatformIcon(sKSurface.Canvas, platform, SKRect.Create(4f, 4f, 56f, 56f));
		value = sKSurface.Snapshot();
		s_chatImages[platform] = value;
		return value;
	}

	private static SKColor ParseChatColour(string colourText, SKColor fallback)
	{
		if (!SKColor.TryParse(colourText.Trim(), out var color))
		{
			return fallback;
		}
		return color.WithAlpha(byte.MaxValue);
	}

	private static NativeRect? ParseChatBounds(string text)
	{
		string[] parts = text.Split(',');
		if (parts.Length != 4 || !parts.All((string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var _)))
		{
			return null;
		}
		int[] bounds = parts.Select((string text) => int.Parse(text, CultureInfo.InvariantCulture)).ToArray();
		int width = bounds[2];
		int height = bounds[3];
		if (width < 100 || width > 16000 || height < 80 || height > 16000 || Math.Abs(bounds[0]) > 64000 || Math.Abs(bounds[1]) > 64000)
		{
			return null;
		}
		return new NativeRect
		{
			Left = bounds[0],
			Top = bounds[1],
			Right = bounds[0] + width,
			Bottom = bounds[1] + height
		};
	}

	private void SeedDemoChatMessages()
	{
		DateTimeOffset now = DateTimeOffset.Now;
		_stream.SeedDemoMessages(Array.AsReadOnly<ChatMessage>(new ChatMessage[7]
		{
			new ChatMessage(ChatPlatform.Twitch, "d1", "PixelPilot", "that clutch was insane 🔥", 2003199u, now, "", ""),
			new ChatMessage(ChatPlatform.YouTube, "d2", "@maya.plays", "hi from Mumbai! loving the stream", 0u, now, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "d3", "gg_andrew", "Cheer100 first time catching you live", 16744272u, now, "100 bits", ""),
			new ChatMessage(ChatPlatform.YouTube, "d4", "@techtalks", "what settings are you running for this? the game looks so smooth on your setup", 0u, now, "", ""),
			new ChatMessage(ChatPlatform.YouTube, "d5", "@rohan_k", "keep it up bro", 0u, now, "₹199.00", ""),
			new ChatMessage(ChatPlatform.Twitch, "d6", "LurkerLuna", "LUL", 10145074u, now, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "d7", "NightOwl", "नमस्ते everyone 👋", 14315734u, now, "", "")
		}));
	}

	private void PlayDemoChatSequence(bool openDrawer)
	{
		_stream.SeedDemoMessages(Array.Empty<ChatMessage>());
		ChatMessage[] demoMessages = new ChatMessage[12]
		{
			new ChatMessage(ChatPlatform.Twitch, "s1", "PixelPilot", "that clutch was insane 🔥", 2003199u, default, "", ""),
			new ChatMessage(ChatPlatform.YouTube, "s2", "@maya.plays", "hi from Mumbai! loving the stream", 0u, default, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "s3", "gg_andrew", "first time catching you live", 16744272u, default, "100 bits", ""),
			new ChatMessage(ChatPlatform.YouTube, "s4", "@rohan_k", "keep it up bro", 0u, default, "₹199.00", ""),
			new ChatMessage(ChatPlatform.Twitch, "s5", "LurkerLuna", "that notch is so clean", 10145074u, default, "", ""),
			new ChatMessage(ChatPlatform.YouTube, "s6", "@techtalks", "what settings are you running?", 0u, default, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "s7", "NightOwl", "नमस्ते everyone 👋", 14315734u, default, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "s8", "SkyHopper", "one more round!", 52945u, default, "", ""),
			new ChatMessage(ChatPlatform.YouTube, "s9", "@lena.draws", "the chat in the corner is genius", 0u, default, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "s10", "BitRunner", "GG", 16766720u, default, "", ""),
			new ChatMessage(ChatPlatform.YouTube, "s11", "@arjun.live", "watching from Delhi ❤️", 0u, default, "", ""),
			new ChatMessage(ChatPlatform.Twitch, "s12", "cozycoder", "how do you get the chat like that?", 16738740u, default, "", "")
		};
		int messageIndex = 0;
		Timer? demoTimer = null;
		demoTimer = new Timer(delegate
		{
			if (messageIndex >= demoMessages.Length)
			{
				demoTimer?.Dispose();
			}
			else
			{
				TwitchChatReader chatReader = _stream;
				ChatMessage message = demoMessages[messageIndex++] with { };
				message.At = DateTimeOffset.Now;
				chatReader.AppendMessage(message);
			}
		}, null, 1800, 1300);
		lock (_hudTimers)
		{
			_hudTimers.Add(demoTimer);
		}
		if (openDrawer)
		{
			RunAfterDelay(1500, () =>
			{
				PostToMainThread(() =>
				{
					ForEachCardPanel((CardPanelController panel) =>
					{
						panel.ChatEnabled = true;
					});
					ShowChatDrawer();
				});
			});
			return;
		}
		PostToMainThread(() =>
		{
			ForEachCardPanel((CardPanelController panel) =>
			{
				panel.ChatEnabled = true;
			});
		});
	}

	private void DisposeChat()
	{
		_chatDrawer?.Dispose();
		_chatReader?.Dispose();
	}
}
