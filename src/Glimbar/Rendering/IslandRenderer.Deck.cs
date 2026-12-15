using System;
using Glimbar.Core.Deck;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawDeckPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		SKRect body = new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		DeckPanelState deckPanelState = content.Deck;
		DeckPendingPhone? deckPendingPhone = deckPanelState.Pending;
		if (deckPendingPhone is not null)
		{
			DrawDeckPairDialog(canvas, body, deckPendingPhone, deckPanelState.Licence, opacity);
			return;
		}
		if (deckPanelState.Modules is { Length: > 0 })
		{
			DrawDeckPairing(canvas, body, deckPanelState, opacity);
		}
		else if (deckPanelState.State == DeckState.On)
		{
			DrawDeckDeviceList(canvas, body, deckPanelState, opacity);
		}
		else
		{
			DrawDeckStatus(canvas, body, deckPanelState, opacity);
		}
	}

	private void DrawDeckInstructions(SKCanvas canvas, float left, float baseline, float maxWidth, float opacity, string title, params string[] lines)
	{
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(title, _bodyFont, maxWidth), left, baseline, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		foreach (string line in lines)
		{
			baseline += 17f;
			DrawText(canvas, EllipsizeText(line, _captionFont, maxWidth), left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private void DrawDeckStatus(SKCanvas canvas, SKRect bounds, DeckPanelState deck, float opacity)
	{
		SKPoint? pointer = GetPanelPointer();
		float buttonY = bounds.Bottom - 14f;
		switch (deck.State)
		{
			case DeckState.Starting:
				DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 26f, bounds.Width, opacity, GlimbarLocalization.Translate("PC Deck"), GlimbarLocalization.Translate("Starting…"));
				break;
			case DeckState.NoNetwork:
				DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 26f, bounds.Width, opacity, GlimbarLocalization.Translate("No network"), GlimbarLocalization.Translate("Connect this PC to Wi-Fi or Ethernet, then try again."));
				DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Try again"), LucideIcon.Refresh, true, IslandHit.DeckToggle, opacity, pointer);
				break;
			case DeckState.PublicNetwork:
				{
					DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 26f, bounds.Width, opacity, GlimbarLocalization.Translate("This network is set to Public"), GlimbarLocalization.Translate("PC Deck can control this PC, so it stays off on Public networks."), GlimbarLocalization.Translate("On your own Wi-Fi, set the network to Private in Windows."));
					float networkRight = DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Network settings"), LucideIcon.Settings, false, IslandHit.DeckNetwork, opacity, pointer) + 6f;
					DrawActionButton(canvas, networkRight, buttonY, GlimbarLocalization.Translate("Try again"), LucideIcon.Refresh, true, IslandHit.DeckToggle, opacity, pointer);
					break;
				}
			case DeckState.Failed:
				DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 26f, bounds.Width, opacity, GlimbarLocalization.Translate("PC Deck could not start"), GlimbarLocalization.Translate("Try again. If it keeps failing, restart Glimbar."));
				DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Try again"), LucideIcon.Refresh, true, IslandHit.DeckToggle, opacity, pointer);
				break;
			default:
				DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 26f, bounds.Width, opacity, GlimbarLocalization.Translate("Your phone, as a deck for this PC"), GlimbarLocalization.Translate("A trackpad, music, apps, and modes for games and slides."), GlimbarLocalization.Translate("Off until you turn it on. Allow each phone here."));
				DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Turn on"), LucideIcon.Power, true, IslandHit.DeckToggle, opacity, pointer);
				break;
		}
	}

	private void DrawDeckPairing(SKCanvas canvas, SKRect bounds, DeckPanelState deck, float opacity)
	{
		SKRect qrBounds = SKRect.Create(bounds.Right - 164f, bounds.Top + (bounds.Height - 164f) / 2f, 164f, 164f);
		DrawDeckQrCode(canvas, deck.Modules, qrBounds, opacity);
		float availableWidth = qrBounds.Left - bounds.Left - 12f;
		DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 18f, availableWidth, opacity, GlimbarLocalization.Translate("Scan with your phone"), GlimbarLocalization.Translate("Same Wi-Fi, in the Deck app."));
		DrawDeckFooter(canvas, bounds.Left, bounds.Top + 62f, availableWidth, deck, opacity);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		string? typedCode = deck.TypedCode;
		if (typedCode != null && typedCode.Length > 3)
		{
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Or type this in the app:"), _captionFont, availableWidth), bounds.Left, bounds.Top + 104f, SKTextAlign.Left, _captionFont, _textPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
			DrawText(canvas, typedCode.Substring(0, 3) + " " + typedCode.Substring(3), bounds.Left, bounds.Top + 131f, SKTextAlign.Left, _monoTitleFont, _textPaint);
		}
		SKPoint? pointer = GetPanelPointer();
		float buttonY = bounds.Bottom - 14f;
		float nextButtonX = DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Turn off"), LucideIcon.Power, false, IslandHit.DeckToggle, opacity, pointer) + 6f;
		if (deck.Phones.Count > 0)
		{
			DrawActionButton(canvas, nextButtonX, buttonY, GlimbarLocalization.Translate("Done"), null, false, IslandHit.DeckCancelCode, opacity, pointer);
		}
	}

	private void DrawDeckQrCode(SKCanvas canvas, bool[][] modules, SKRect bounds, float opacity)
	{
		float scaleX = canvas.TotalMatrix.ScaleX;
		_fillPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(bounds, ScaleByPanelFactor(12f)), _fillPaint);
		int moduleCount = modules.Length;
		float cellSize = MathF.Max(1f, MathF.Floor((bounds.Width - 16f) * scaleX / (float)moduleCount)) / scaleX;
		float left = MathF.Round((bounds.Left + (bounds.Width - cellSize * (float)moduleCount) / 2f) * scaleX) / scaleX;
		float top = MathF.Round((bounds.Top + (bounds.Height - cellSize * (float)moduleCount) / 2f) * scaleX) / scaleX;
		_fillPaint.Color = SKColors.Black.WithAlpha((byte)(255f * opacity));
		_fillPaint.IsAntialias = false;
		for (int row = 0; row < moduleCount; row++)
		{
			for (int column = 0; column < moduleCount; column++)
			{
				if (modules[row][column])
				{
					canvas.DrawRect(left + (float)column * cellSize, top + (float)row * cellSize, cellSize, cellSize, _fillPaint);
				}
			}
		}
		_fillPaint.IsAntialias = true;
	}

	private void DrawDeckPairDialog(SKCanvas canvas, SKRect bounds, DeckPendingPhone phone, DeckLicenceState licence, float opacity)
	{
		DrawDeckInstructions(canvas, bounds.Left, bounds.Top + 26f, bounds.Width, opacity, GlimbarLocalization.Translate("Allow this phone to control your PC?"), phone.Name + " · " + phone.Address, GlimbarLocalization.Translate("It can use the mouse and keyboard and open apps."), GlimbarLocalization.Translate("Only allow a phone you know."));
		DrawDeckLicenceMessage(canvas, bounds.Left, bounds.Top + 103f, bounds.Width, licence, opacity);
		SKPoint? pointer = GetPanelPointer();
		float buttonY = bounds.Bottom - 14f;
		float allowRight = DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Allow"), LucideIcon.Check, true, IslandHit.DeckAllow, opacity, pointer) + 6f;
		DrawActionButton(canvas, allowRight, buttonY, GlimbarLocalization.Translate("Refuse"), LucideIcon.X, false, IslandHit.DeckRefuse, opacity, pointer);
	}

	private void DrawDeckDeviceList(SKCanvas canvas, SKRect bounds, DeckPanelState deck, float opacity)
	{
		SKPoint? pointer = GetPanelPointer();
		float listTop = bounds.Top + 18f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, GlimbarLocalization.Translate("PC Deck is on"), bounds.Left, listTop, SKTextAlign.Left, _bodyFont, _textPaint);
		listTop += 12f;
		if (deck.Phones.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("No phones yet. Add one to scan the code."), bounds.Left, listTop + 16f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		int visibleCount = Math.Min(deck.Phones.Count, 3);
		for (int index = 0; index < visibleCount; index++)
		{
			DeckPhoneRow deckPhoneRow = deck.Phones[index];
			float rowY = listTop + 26f * ((float)index + 0.5f);
			_fillPaint.Color = (deckPhoneRow.Live ? GetAccentColor() : GetForegroundColor().WithAlpha(64)).WithAlpha((byte)((float)(deckPhoneRow.Live ? 255 : 64) * opacity));
			canvas.DrawRect(SKRect.Create(bounds.Left + 1f, rowY - 2.5f, 5f, 5f), _fillPaint);
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(224f * opacity));
			DrawText(canvas, EllipsizeText(deckPhoneRow.Name, _captionFont, bounds.Width - 130f), bounds.Left + 14f, rowY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, deckPhoneRow.Live ? GlimbarLocalization.Translate("Connected") : GlimbarLocalization.Translate("Allowed"), bounds.Right - 32f, rowY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
			SKRect forgetButton = SKRect.Create(bounds.Right - 24f, rowY - 12f, 24f, 24f);
			IconPainter.DrawCenteredIcon(canvas, LucideIcon.X, forgetButton.MidX, forgetButton.MidY, 12f, GetMutedTextColor(IsPointInRect(pointer, forgetButton) ? 255 : 128, opacity));
			RegisterHit(IslandHit.DeckRemovePhone, forgetButton, index);
		}
		float buttonY = bounds.Bottom - 14f;
		DrawDeckFooter(canvas, bounds.Left, buttonY - 38f, bounds.Width, deck, opacity);
		float nextButtonX = DrawActionButton(canvas, bounds.Left, buttonY, GlimbarLocalization.Translate("Turn off"), LucideIcon.Power, false, IslandHit.DeckToggle, opacity, pointer) + 6f;
		DrawActionButton(canvas, nextButtonX, buttonY, GlimbarLocalization.Translate("Add phone"), LucideIcon.Plus, true, IslandHit.DeckAddPhone, opacity, pointer);
	}

	private void DrawDeckFooter(SKCanvas canvas, float left, float baseline, float maxWidth, DeckPanelState deck, float opacity)
	{
		DrawDeckLicenceMessage(canvas, left, baseline, maxWidth, deck.Licence, opacity);
	}

	private void DrawDeckLicenceMessage(SKCanvas canvas, float left, float baseline, float maxWidth, DeckLicenceState licence, float opacity)
	{
		string? message = licence switch
		{
			DeckLicenceState.SignIn => GlimbarLocalization.Translate("Deck could not verify your account."),
			DeckLicenceState.Offline => GlimbarLocalization.Translate("Deck verification is unavailable."),
			DeckLicenceState.Refused => GlimbarLocalization.Translate("This account does not have access to Deck."),
			_ => null,
		};
		if (message == null)
		{
			return;
		}
		_textPaint.Color = ((licence == DeckLicenceState.Refused) ? _removeRed.WithAlpha((byte)(240f * opacity)) : GetForegroundColor().WithAlpha((byte)(224f * opacity)));
		foreach (string line in WrapTextLines(message, _captionFont, maxWidth, 2))
		{
			DrawText(canvas, line, left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			baseline += 17f;
		}
	}
}
