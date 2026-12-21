using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Agents;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

// The 3x reference has a ~4.6 px inner rim on a ~120 px island (~3.9% of height, ~0.9% of width).
// Glimbar's compact pill is wider (212x36 DIP), so a full 2 DIP inside the shape matches the visual weight
// and stays a crisp 3 physical pixels at 150% DPI instead of bleeding half its width onto the desktop.
internal static class IslandKeyline
{
	internal const float StrokeWidth = 2f;

	internal const float Inset = StrokeWidth / 2f;

	private const byte NeutralAlpha = 42;
	private const byte NeutralGlassAlpha = 58;
	private const byte TintAlpha = 56;

	private static readonly SKColor SuccessColor = new(48, 209, 88);
	private static readonly SKColor DangerColor = new(255, 69, 58);

	internal static float NeutralWeight(HudKind kind, float hudProgress) =>
		kind == HudKind.InputSwitch && hudProgress > 0.001f ? 1f : 0f;

	internal static SKColor ResolveDisplayed(ThemePalette theme, bool useGlass, bool lightSurface, float edgeStrength, float expansion,
		PanelContent content, IslandActivity previousActivity, IslandActivity currentActivity, bool transitioning, float morph,
		float neutralHudWeight = 0f)
	{
		SKColor color = ResolveActivityColor(theme, useGlass, lightSurface, edgeStrength, expansion, content,
			previousActivity, currentActivity, transitioning, morph);
		if (neutralHudWeight <= 0f)
			return color;
		SKColor neutral = ResolveColor(ActivityKeylineTone.Neutral, theme, useGlass, lightSurface, edgeStrength, expansion);
		return Mix(color, neutral, neutralHudWeight);
	}

	private static SKColor ResolveActivityColor(ThemePalette theme, bool useGlass, bool lightSurface, float edgeStrength, float expansion,
		PanelContent content, IslandActivity previousActivity, IslandActivity currentActivity, bool transitioning, float morph)
	{
		ActivityKeylineTone current = ResolveTone(currentActivity, content);
		SKColor currentColor = ResolveColor(current, theme, useGlass, lightSurface, edgeStrength, expansion);
		if (!transitioning)
			return currentColor;

		ActivityKeylineTone previous = ResolveTone(previousActivity, content);
		if (previous == current)
			return currentColor;
		SKColor previousColor = ResolveColor(previous, theme, useGlass, lightSurface, edgeStrength, expansion);
		float oldWeight = CompanionPainter.SlotOutWeight(morph);
		float newWeight = CompanionPainter.SlotInWeight(morph);
		if (current == ActivityKeylineTone.None)
			return Mix(currentColor, previousColor, oldWeight);
		if (previous == ActivityKeylineTone.None)
			return Mix(previousColor, currentColor, newWeight);
		float total = oldWeight + newWeight;
		return total <= 0.001f ? currentColor : Mix(previousColor, currentColor, newWeight / total);
	}

	internal static ActivityKeylineTone ResolveTone(IslandActivity activity, PanelContent content)
	{
		AgentState agentState = content.Agents.Lead?.State ?? AgentState.Unknown;
		bool downloadStalled = content.Downloads.Count > 0 && content.Downloads[0].IsStalled;
		return ActivityKeylineRules.Resolve(activity,
			timerOnBreak: content.Timer.Phase == TimerPhase.Break,
			callMuted: content.Call.Muted,
			downloadStalled: downloadStalled,
			agentWaiting: agentState == AgentState.Waiting,
			agentError: agentState == AgentState.Error,
			agentWorking: agentState == AgentState.Working,
			agentDone: agentState == AgentState.Done);
	}

	private static SKColor ResolveColor(ActivityKeylineTone tone, ThemePalette theme, bool useGlass, bool lightSurface,
		float edgeStrength, float expansion)
	{
		SKColor baseEdge = theme.Edge is { } edge && (useGlass || !theme.Glass)
			? edge.WithAlpha((byte)((useGlass ? 102 : 76) * edgeStrength))
			: (lightSurface ? SKColors.Black : SKColors.White).WithAlpha((byte)((useGlass ? NeutralGlassAlpha : NeutralAlpha) * edgeStrength));
		if (tone == ActivityKeylineTone.None)
			return baseEdge;

		SKColor neutral = lightSurface
			? SKColors.Black.WithAlpha((byte)(NeutralAlpha * edgeStrength))
			: SKColors.White.WithAlpha((byte)((useGlass ? NeutralGlassAlpha : NeutralAlpha) * edgeStrength));
		if (tone == ActivityKeylineTone.Neutral)
			return neutral;

		SKColor tint = (tone switch
		{
			ActivityKeylineTone.Accent => theme.Accent,
			ActivityKeylineTone.Success => SuccessColor,
			ActivityKeylineTone.Warning => IslandPaintColors.WaitingAmber,
			ActivityKeylineTone.Danger => DangerColor,
			_ => theme.Accent
		}).WithAlpha((byte)(TintAlpha * edgeStrength));
		// Opening washes the accent back to the neutral keyline; closing restores it.
		return Mix(tint, neutral, Math.Clamp(expansion, 0f, 1f));
	}

	private static SKColor Mix(SKColor from, SKColor to, float amount)
	{
		amount = Math.Clamp(amount, 0f, 1f);
		byte Channel(byte start, byte end) => (byte)Math.Clamp((int)MathF.Round(start + (end - start) * amount), 0, 255);
		return new SKColor(Channel(from.Red, to.Red), Channel(from.Green, to.Green), Channel(from.Blue, to.Blue), Channel(from.Alpha, to.Alpha));
	}
}
