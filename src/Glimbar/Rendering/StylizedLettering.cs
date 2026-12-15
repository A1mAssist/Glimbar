using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class StylizedLettering
{
	internal sealed class LetteringStroke
	{
		public SKPoint Position;

		public float DistanceAlongContour;

		public bool IsSegmentStart;

		public SKPoint IncomingTangent;

		public SKPoint OutgoingTangent;
	}

	internal sealed class LetteringGlyph
	{
		public float DistanceAlongContour;

		public SKPoint Direction;

		public float Length;

		public float Reach;

		public float SweepFactor;

		public SKPoint Anchor;

		public bool IsPrimaryTip;

		public bool SuppressNearbySpurs;

		public bool IsSuppressed;
	}

	public sealed record LetteringStyle
	{
		public float Track { get; set; }

		public float TopLen { get; set; }

		public float BottomLen { get; set; }

		public float SweepLen { get; set; }

		public float Spur { get; set; }

		public float Reach { get; set; }

		public float Power { get; set; }

		public float Condense { get; set; }

		public LetteringStyle(float track = 0.02f, float topLen = 0.3f, float bottomLen = 0.36f, float sweepLen = 0.68f, float spur = 0.065f, float reach = 0.3f, float power = 2.1f, float condense = 1f)
		{
			this.Track = track;
			this.TopLen = topLen;
			this.BottomLen = bottomLen;
			this.SweepLen = sweepLen;
			this.Spur = spur;
			this.Reach = reach;
			this.Power = power;
			this.Condense = condense;
		}

		public void Deconstruct(
			out float track,
			out float topLen,
			out float bottomLen,
			out float sweepLen,
			out float spur,
			out float reach,
			out float power,
			out float condense)
		{
			track = Track;
			topLen = TopLen;
			bottomLen = BottomLen;
			sweepLen = SweepLen;
			spur = Spur;
			reach = Reach;
			power = Power;
			condense = Condense;
		}
	}

	[StructLayout(LayoutKind.Auto)]
	internal struct LetteringLines
	{
		public List<(SKPoint[] P, int Kind, float W)> Segments;

		public List<LetteringStroke> CurrentContour;

		public float SampleSpacing;

		public List<List<LetteringStroke>> Contours;
	}

	private sealed class LetteringLayout(float height, float position, int index, int count, SKRect bounds, LetteringStyle style)
	{
		private bool IsFirst => index == 0;
		private bool IsLast => index == count - 1;
		public readonly List<(int Contour, LetteringGlyph S)> Glyphs = new();
		public readonly HashSet<LetteringStroke> Used = new();
		public readonly List<(SKPoint, bool)> Tips = new();

		internal bool IsUpperCorner((int Contour, LetteringStroke Pt, SKPoint Tip, float Sharp) corner)
		{
			if (corner.Sharp > 0.55f && corner.Tip.Y < -0.25f)
			{
				return corner.Pt.Position.Y < (0f - height) * 0.62f;
			}
			return false;
		}

		internal float UpperPriority((int Contour, LetteringStroke Pt, SKPoint Tip, float Sharp) corner)
		{
			return corner.Pt.Position.Y - corner.Sharp * height * 0.05f;
		}

		internal bool IsLowerCorner((int Contour, LetteringStroke Pt, SKPoint Tip, float Sharp) corner)
		{
			if (corner.Sharp > 0.55f && corner.Tip.Y > 0.25f)
			{
				return corner.Pt.Position.Y > (0f - height) * 0.38f;
			}
			return false;
		}

		internal float LowerPriority((int Contour, LetteringStroke Pt, SKPoint Tip, float Sharp) corner)
		{
			return corner.Pt.Position.Y + corner.Sharp * height * 0.05f;
		}

		internal void AddTips(List<(int Contour, LetteringStroke Pt, SKPoint Tip, float Sharp)> list, bool upper)
		{
			int tipCount = 0;
			float verticalSign = upper ? -1f : 1f;
			if ((IsFirst | IsLast) && count > 1 && list.Count > 0)
			{
				var verticalCorners = list.Where(filteredCorner => Math.Abs(filteredCorner.Tip.Y) >= 0.6f).ToList();
				var candidates = verticalCorners.Count > 0 ? verticalCorners : list;
				var edgeCorner = IsFirst
					? candidates.OrderBy(leftmostCorner => leftmostCorner.Pt.Position.X).First()
					: candidates.OrderByDescending(rightmostCorner => rightmostCorner.Pt.Position.X).First();
				float outwardSign = (IsFirst ? (-1f) : 1f);
				float relativeX = (edgeCorner.Pt.Position.X - bounds.Left) / Math.Max(1f, bounds.Width);
				float sweepStrength = Math.Clamp(((IsFirst ? (1f - relativeX) : relativeX) - 0.45f) / 0.35f, 0f, 1f);
				SKPoint sweepDirection = StylizedLettering.Normalize(new SKPoint(outwardSign * (upper ? 0.7f : 0.5f) * (0.15f + 0.85f * sweepStrength), verticalSign));
				float sweepLength = height * style.SweepLen * (upper ? 0.75f : 1f) * ((count > 8) ? 0.8f : 1f) * (0.6f + 0.4f * sweepStrength);
				Glyphs.Add((edgeCorner.Contour, new LetteringGlyph
				{
					DistanceAlongContour = edgeCorner.Pt.DistanceAlongContour,
					Direction = sweepDirection,
					Length = sweepLength,
					Reach = height * style.Reach * (1f + 1.1f * sweepStrength),
					SweepFactor = ((sweepStrength > 0.5f) ? 1f : 0f),
					Anchor = edgeCorner.Pt.Position,
					IsPrimaryTip = true,
					SuppressNearbySpurs = (sweepStrength > 0.5f)
				}));
				Used.Add(edgeCorner.Pt);
				tipCount++;
				Tips.Add((new SKPoint(edgeCorner.Pt.Position.X + sweepDirection.X * sweepLength, edgeCorner.Pt.Position.Y + sweepDirection.Y * sweepLength), upper));
			}
			bool isMiddleLetter = count >= 3 && index == count / 2;
			bool allowTip = isMiddleLetter || StylizedLettering.HashToUnitFloat(index * 17 + (upper ? 3 : 5), count * 13 + 1) < ((count <= 5) ? 0.35f : (upper ? 0.6f : 0.8f));
			foreach (var corner in list)
			{
				if (tipCount >= 1 || !allowTip)
				{
					break;
				}
				if (!Used.Contains(corner.Pt) && !(Math.Abs(corner.Tip.Y) < 0.6f))
				{
					float lengthVariation = StylizedLettering.HashToUnitFloat(index * 7 + (upper ? 1 : 2), tipCount + count * 31);
					float tipLength = upper
						? height * style.TopLen * (isMiddleLetter ? 1.7f : (0.45f + 0.6f * lengthVariation))
						: height * style.BottomLen * ((isMiddleLetter && count <= 5) ? 1.5f : (0.5f + 0.5f * lengthVariation + 0.5f * position * position));
					SKPoint tipDirection = StylizedLettering.Normalize(new SKPoint(Math.Clamp(corner.Tip.X * 0.25f, -0.2f, 0.2f), verticalSign));
					Glyphs.Add((corner.Contour, new LetteringGlyph
					{
						DistanceAlongContour = corner.Pt.DistanceAlongContour,
						Direction = tipDirection,
						Length = tipLength,
						Reach = height * style.Reach,
						SweepFactor = 0f,
						Anchor = corner.Pt.Position,
						IsPrimaryTip = true
					}));
					Used.Add(corner.Pt);
					Tips.Add((StylizedLettering.GetTipPosition(corner.Pt.Position, tipDirection, tipLength, 0f), upper));
					tipCount++;
				}
			}
		}
	}

	public static (List<SKPath> Parts, List<SKPoint> Glints) BuildLettering(string text, float height, Func<string, float, (SKPath? Path, float Advance)>? other = null, Func<string, char, float, SKPath?>? accent = null, LetteringStyle? tuning = null)
	{
		LetteringStyle style = tuning ?? new LetteringStyle();
		var elements = SplitTextElements(text.ToUpperInvariant());
		var parts = new List<SKPath>();
		var tips = new List<(SKPoint Point, bool IsTop)>();
		int letterCount = elements.Count(letter => letter.Capital != '\0');
		float widthScale = style.Condense * ((letterCount <= 4) ? 1f : Math.Max(0.58f, 1f - (float)(letterCount - 4) * 0.055f));
		float penX = 0f;
		int letterIndex = 0;
		for (int elementIndex = 0; elementIndex < elements.Count; elementIndex++)
		{
			var (element, capital) = elements[elementIndex];
			if (capital == '\0')
			{
				if (other == null || element.All(char.IsWhiteSpace))
				{
					penX += height * 0.3f;
					continue;
				}
				StringBuilder fallbackRun = new StringBuilder(element);
				while (elementIndex + 1 < elements.Count && elements[elementIndex + 1].Capital == '\0' && !elements[elementIndex + 1].Text.All(char.IsWhiteSpace))
				{
					fallbackRun.Append(elements[++elementIndex].Text);
				}
				var (fallbackPath, advance) = other(fallbackRun.ToString(), height);
				if (fallbackPath != null)
				{
					var otherOffset = SKMatrix.CreateTranslation(penX, 0f);
					fallbackPath.Transform(in otherOffset);
					parts.Add(fallbackPath);
					penX += advance + height * style.Track;
				}
				continue;
			}
			using SKPath? basePath = LetteringGlyphPaths.BuildGlyphPath(capital, letterCount > 1 && letterIndex == 0, letterCount > 1 && letterIndex == letterCount - 1, letterCount > 7);
			if (basePath == null)
			{
				penX += height * 0.3f;
				continue;
			}
			var scale = SKMatrix.CreateScale(height * widthScale, height);
			basePath.Transform(in scale);
			var baseline = SKMatrix.CreateTranslation(0f, 0f - height);
			basePath.Transform(in baseline);
			float right = basePath.TightBounds.Right;
			float midX = basePath.TightBounds.MidX;
			float relativePosition = ((letterCount <= 1) ? 0f : ((float)letterIndex / (float)(letterCount - 1) * 2f - 1f));
			SKPath styledPath = StylizeGlyph(basePath, height, relativePosition, letterIndex, letterCount, style, out List<(SKPoint, bool)> letterTips);
			var letterOffset = SKMatrix.CreateTranslation(penX, 0f);
			styledPath.Transform(in letterOffset);
			parts.Add(styledPath);
			if (element.Length > 1 || element[0] != capital)
			{
				SKPath? accentPath = accent?.Invoke(element, capital, height);
				if (accentPath != null)
				{
					var accentOffset = SKMatrix.CreateTranslation(penX + midX, 0f);
					accentPath.Transform(in accentOffset);
					parts.Add(accentPath);
				}
			}
			foreach (var (tip, isTop) in letterTips)
			{
				tips.Add((new SKPoint(tip.X + penX, tip.Y), isTop));
			}
			penX += right + height * style.Track;
			letterIndex++;
		}
		List<SKPoint> glints = new List<SKPoint>();
		if (tips.Count > 0 && letterCount >= 5)
		{
			float left = tips.Min(tip => tip.Point.X);
			float right = tips.Max(tip => tip.Point.X);
			float span = Math.Max(1f, right - left);
			SKPoint leftGlint = tips.Where(tip => tip.IsTop && tip.Point.X < left + span * 0.3f)
				.OrderBy(tip => tip.Point.Y).FirstOrDefault().Point;
			SKPoint rightGlint = tips.Where(tip => tip.IsTop && tip.Point.X > right - span * 0.3f)
				.OrderBy(tip => tip.Point.Y).FirstOrDefault().Point;
			if (leftGlint != default(SKPoint))
			{
				glints.Add(leftGlint);
			}
			if (rightGlint != default(SKPoint) && rightGlint != leftGlint)
			{
				glints.Add(rightGlint);
			}
		}
		return (Parts: parts, Glints: glints);
	}

	private static List<(string Text, char Capital)> SplitTextElements(string text)
	{
		List<(string, char)> elements = new List<(string, char)>();
		TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(text.Normalize(NormalizationForm.FormC));
		while (enumerator.MoveNext())
		{
			string textElement = enumerator.GetTextElement();
			elements.Add((textElement, GetBaseCapital(textElement)));
		}
		return elements;
	}

	private static char GetBaseCapital(string element)
	{
		if (element.Length == 1 && LetteringGlyphPaths.HasGlyph(element[0]))
		{
			return element[0];
		}
		string text = element.Normalize(NormalizationForm.FormD);
		if (!LetteringGlyphPaths.HasGlyph(text[0]))
		{
			return '\0';
		}
		for (int index = 1; index < text.Length; index++)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(text[index]) != UnicodeCategory.NonSpacingMark)
			{
				return '\0';
			}
		}
		return text[0];
	}

	private static float HashToUnitFloat(int seed, int index)
	{
		int hash = seed * 374761393 + index * 668265263 + 1013904223;
		int mixed = (hash ^ (hash >> 13)) * 1274126177;
		return (float)((mixed ^ (mixed >> 16)) & 0xFFFF) / 65535f;
	}

	private static SKPoint Normalize(SKPoint vector)
	{
		float length = MathF.Sqrt(vector.X * vector.X + vector.Y * vector.Y);
		if (!(length < 1E-06f))
		{
			return new SKPoint(vector.X / length, vector.Y / length);
		}
		return new SKPoint(0f, 0f);
	}

	private static SKPoint Rotate(SKPoint vector, float radians)
	{
		float cos = MathF.Cos(radians);
		float sin = MathF.Sin(radians);
		return new SKPoint(vector.X * cos - vector.Y * sin, vector.X * sin + vector.Y * cos);
	}

	private static SKPath StylizeGlyph(SKPath path, float height, float relativePosition, int letterIndex, int letterCount, LetteringStyle style, out List<(SKPoint, bool)> tipsOut)
	{
		var layout = new LetteringLayout(height, relativePosition, letterIndex, letterCount, path.TightBounds, style);
		tipsOut = layout.Tips;
		var contours = SampleContours(path, height);
		var corners = new List<(int Contour, LetteringStroke Pt, SKPoint Tip, float Sharp)>();
		for (int index = 0; index < contours.Count; index++)
		{
			foreach (LetteringStroke stroke in contours[index])
			{
				if (!stroke.IsSegmentStart)
				{
					continue;
				}
				float tangentDot = stroke.IncomingTangent.X * stroke.OutgoingTangent.X + stroke.IncomingTangent.Y * stroke.OutgoingTangent.Y;
				if (tangentDot > 0.8f)
				{
					continue;
				}
				SKPoint tipDirection = Normalize(new SKPoint(stroke.IncomingTangent.X - stroke.OutgoingTangent.X, stroke.IncomingTangent.Y - stroke.OutgoingTangent.Y));
				if (tipDirection.X != 0f || tipDirection.Y != 0f)
				{
					float probeDistance = height * 0.012f;
					if (!path.Contains(stroke.Position.X + tipDirection.X * probeDistance, stroke.Position.Y + tipDirection.Y * probeDistance) && path.Contains(stroke.Position.X - tipDirection.X * probeDistance, stroke.Position.Y - tipDirection.Y * probeDistance))
					{
						corners.Add((index, stroke, tipDirection, 1f - tangentDot));
					}
				}
			}
		}
		var upper = corners.Where(layout.IsUpperCorner).OrderBy(layout.UpperPriority).ToList();
		var lower = corners.Where(layout.IsLowerCorner).OrderByDescending(layout.LowerPriority).ToList();
		layout.AddTips(upper, true);
		layout.AddTips(lower, false);
		foreach (var corner in corners)
		{
			if (!layout.Used.Contains(corner.Pt))
			{
				float spurLength = height * style.Spur * (0.8f + 0.4f * HashToUnitFloat(letterIndex * 13 + (int)corner.Pt.DistanceAlongContour, 5)) * (0.5f + 0.5f * Math.Min(1f, corner.Sharp));
				layout.Glyphs.Add((corner.Contour, new LetteringGlyph
				{
					DistanceAlongContour = corner.Pt.DistanceAlongContour,
					Direction = corner.Tip,
					Length = spurLength,
					Reach = height * style.Reach * 0.6f,
					SweepFactor = 0f,
					Anchor = corner.Pt.Position
				}));
			}
		}
		using var builder = new SKPathBuilder
		{
			FillType = path.FillType
		};
		for (int contourIndex = 0; contourIndex < contours.Count; contourIndex++)
		{
			List<LetteringStroke> contour = contours[contourIndex];
			if (contour.Count < 3)
			{
				continue;
			}
			float perimeter = contour[^1].DistanceAlongContour + Distance(contour[^1].Position, contour[0].Position);
			var features = layout.Glyphs.Where(entry => entry.Contour == contourIndex)
				.Select(entry => entry.S)
				.OrderBy(feature => feature.DistanceAlongContour)
				.ToList();
			foreach (LetteringGlyph primaryTip in features.Where(feature => feature.SuppressNearbySpurs))
			{
				foreach (LetteringGlyph spur in features)
				{
					if (!spur.IsPrimaryTip)
					{
						float gap = Math.Abs(spur.DistanceAlongContour - primaryTip.DistanceAlongContour);
						gap = Math.Min(gap, perimeter - gap);
						if (gap < primaryTip.Reach * 0.8f)
						{
							spur.IsSuppressed = true;
						}
					}
				}
			}
			features = features.Where(feature => !feature.IsSuppressed).ToList();
			float[] backwardReach = new float[features.Count];
			float[] forwardReach = new float[features.Count];
			for (int i = 0; i < features.Count; i++)
			{
				LetteringGlyph current = features[i];
				LetteringGlyph previous = features[(i - 1 + features.Count) % features.Count];
				LetteringGlyph next = features[(i + 1) % features.Count];
				float previousGap = ((features.Count == 1) ? perimeter : ((current.DistanceAlongContour - previous.DistanceAlongContour + perimeter) % perimeter));
				float nextGap = ((features.Count == 1) ? perimeter : ((next.DistanceAlongContour - current.DistanceAlongContour + perimeter) % perimeter));
				if (previousGap <= 0f)
				{
					previousGap = perimeter;
				}
				if (nextGap <= 0f)
				{
					nextGap = perimeter;
				}
				backwardReach[i] = Math.Min(current.Reach, previousGap * ((previous.IsPrimaryTip && !current.IsPrimaryTip) ? 0.3f : ((current.IsPrimaryTip && !previous.IsPrimaryTip) ? 0.7f : 0.5f)));
				forwardReach[i] = Math.Min(current.Reach, nextGap * ((next.IsPrimaryTip && !current.IsPrimaryTip) ? 0.3f : ((current.IsPrimaryTip && !next.IsPrimaryTip) ? 0.7f : 0.5f)));
			}
			bool started = false;
			foreach (LetteringStroke sample in contour)
			{
				SKPoint position = sample.Position;
				float offsetX = 0f;
				float offsetY = 0f;
				for (int j = 0; j < features.Count; j++)
				{
					LetteringGlyph feature = features[j];
					float signedDistance = sample.DistanceAlongContour - feature.DistanceAlongContour;
					if (signedDistance > perimeter / 2f)
					{
						signedDistance -= perimeter;
					}
					else if (signedDistance < (0f - perimeter) / 2f)
					{
						signedDistance += perimeter;
					}
					float reach = ((signedDistance < 0f) ? backwardReach[j] : forwardReach[j]);
					float distance = Math.Abs(signedDistance);
					if (!(distance >= reach))
					{
						float weight = MathF.Pow(1f - distance / reach, (feature.SweepFactor != 0f) ? (style.Power * 0.62f) : style.Power);
						SKPoint direction = ((feature.SweepFactor == 0f) ? feature.Direction : Normalize(new SKPoint(feature.Direction.X * (0.25f + 0.75f * weight), feature.Direction.Y)));
						offsetX += direction.X * feature.Length * weight;
						offsetY += direction.Y * feature.Length * weight;
					}
				}
				position = new SKPoint(position.X + offsetX, position.Y + offsetY);
				if (!started)
				{
					builder.MoveTo(position);
					started = true;
				}
				else
				{
					builder.LineTo(position);
				}
			}
			builder.Close();
		}
		return builder.Detach();
	}

	private static SKPoint GetTipPosition(SKPoint origin, SKPoint direction, float length, float angle)
	{
		SKPoint tipDirection = ((angle == 0f) ? direction : Rotate(direction, angle * 0.65f));
		return new SKPoint(origin.X + tipDirection.X * length, origin.Y + tipDirection.Y * length);
	}

	private static float Distance(SKPoint start, SKPoint end)
	{
		return MathF.Sqrt((start.X - end.X) * (start.X - end.X) + (start.Y - end.Y) * (start.Y - end.Y));
	}

	private static List<List<LetteringStroke>> SampleContours(SKPath path, float height)
	{
		var sampling = new LetteringLines
		{
			SampleSpacing = Math.Max(0.6f, height / 160f),
			Contours = new List<List<LetteringStroke>>(),
			Segments = new List<(SKPoint[], int, float)>()
		};
		using SKPath.RawIterator rawIterator = path.CreateRawIterator();
		SKPoint[] points = new SKPoint[4];
		SKPoint start = SKPoint.Empty;
		SKPoint current = SKPoint.Empty;
		SKPathVerb verb;
		while ((verb = rawIterator.Next(points)) != SKPathVerb.Done)
		{
			switch (verb)
			{
				case SKPathVerb.Move:
					if (sampling.Segments.Count > 0)
					{
						if (Distance(current, start) > 0.001f)
						{
							sampling.Segments.Add((new SKPoint[2] { current, start }, 1, 0f));
						}
						FinishContour(ref sampling);
					}
					start = (current = points[0]);
					break;
				case SKPathVerb.Line:
					sampling.Segments.Add((new SKPoint[2]
					{
					points[0],
					points[1]
					}, 1, 0f));
					current = points[1];
					break;
				case SKPathVerb.Quad:
					sampling.Segments.Add((new SKPoint[3]
					{
					points[0],
					points[1],
					points[2]
					}, 2, 0f));
					current = points[2];
					break;
				case SKPathVerb.Conic:
					sampling.Segments.Add((new SKPoint[3]
					{
					points[0],
					points[1],
					points[2]
					}, 4, rawIterator.ConicWeight()));
					current = points[2];
					break;
				case SKPathVerb.Cubic:
					sampling.Segments.Add((new SKPoint[4]
					{
					points[0],
					points[1],
					points[2],
					points[3]
					}, 3, 0f));
					current = points[3];
					break;
				case SKPathVerb.Close:
					if (Distance(current, start) > 0.001f)
					{
						sampling.Segments.Add((new SKPoint[2] { current, start }, 1, 0f));
					}
					FinishContour(ref sampling);
					current = start;
					break;
			}
		}
		if (sampling.Segments.Count > 0)
		{
			if (Distance(current, start) > 0.001f)
			{
				sampling.Segments.Add((new SKPoint[2] { current, start }, 1, 0f));
			}
			FinishContour(ref sampling);
		}
		return sampling.Contours;
	}

	private static SKPoint EvaluateCurve((SKPoint[] P, int Kind, float W) curveSpec, float t)
	{
		SKPoint[] points = curveSpec.P;
		float oneMinusT = 1f - t;
		switch (curveSpec.Kind)
		{
			case 1:
				return new SKPoint(points[0].X * oneMinusT + points[1].X * t, points[0].Y * oneMinusT + points[1].Y * t);
			case 2:
				return new SKPoint(oneMinusT * oneMinusT * points[0].X + 2f * oneMinusT * t * points[1].X + t * t * points[2].X, oneMinusT * oneMinusT * points[0].Y + 2f * oneMinusT * t * points[1].Y + t * t * points[2].Y);
			case 4:
				{
					float conicWeight = curveSpec.W;
					float denominator = oneMinusT * oneMinusT + 2f * conicWeight * oneMinusT * t + t * t;
					return new SKPoint((oneMinusT * oneMinusT * points[0].X + 2f * conicWeight * oneMinusT * t * points[1].X + t * t * points[2].X) / denominator, (oneMinusT * oneMinusT * points[0].Y + 2f * conicWeight * oneMinusT * t * points[1].Y + t * t * points[2].Y) / denominator);
				}
			default:
				return new SKPoint(oneMinusT * oneMinusT * oneMinusT * points[0].X + 3f * oneMinusT * oneMinusT * t * points[1].X + 3f * oneMinusT * t * t * points[2].X + t * t * t * points[3].X, oneMinusT * oneMinusT * oneMinusT * points[0].Y + 3f * oneMinusT * oneMinusT * t * points[1].Y + 3f * oneMinusT * t * t * points[2].Y + t * t * t * points[3].Y);
		}
	}

	private static float EstimateCurveLength((SKPoint[] P, int Kind, float W) curveSpec)
	{
		if (curveSpec.Kind == 1)
		{
			return Distance(curveSpec.P[0], curveSpec.P[1]);
		}
		float length = 0f;
		SKPoint previousPoint = curveSpec.P[0];
		for (int index = 1; index <= 8; index++)
		{
			SKPoint samplePoint = EvaluateCurve(curveSpec, (float)index / 8f);
			length += Distance(previousPoint, samplePoint);
			previousPoint = samplePoint;
		}
		return length;
	}

	private static SKPoint GetStartTangent((SKPoint[] P, int Kind, float W) curveSpec)
	{
		for (int index = 1; index < curveSpec.P.Length; index++)
		{
			if (Distance(curveSpec.P[0], curveSpec.P[index]) > 0.001f)
			{
				return Normalize(new SKPoint(curveSpec.P[index].X - curveSpec.P[0].X, curveSpec.P[index].Y - curveSpec.P[0].Y));
			}
		}
		return new SKPoint(0f, 0f);
	}

	private static SKPoint GetEndTangent((SKPoint[] P, int Kind, float W) curveSpec)
	{
		SKPoint endPoint = curveSpec.P[^1];
		for (int pointIndex = curveSpec.P.Length - 2; pointIndex >= 0; pointIndex--)
		{
			if (Distance(endPoint, curveSpec.P[pointIndex]) > 0.001f)
			{
				return Normalize(new SKPoint(endPoint.X - curveSpec.P[pointIndex].X, endPoint.Y - curveSpec.P[pointIndex].Y));
			}
		}
		return new SKPoint(0f, 0f);
	}

	internal static void FinishContour(ref LetteringLines sampling)
	{
		if (sampling.Segments.Count == 0)
		{
			return;
		}
		var segments = sampling.Segments.Where(segment => Distance(segment.P[0], segment.P[^1]) > 0.001f || segment.Kind != 1).ToList();
		if (segments.Count < 2)
		{
			sampling.Segments.Clear();
			return;
		}
		sampling.CurrentContour = new List<LetteringStroke>();
		for (int index = 0; index < segments.Count; index++)
		{
			var current = segments[index];
			var previous = segments[(index - 1 + segments.Count) % segments.Count];
			LetteringStroke start = new LetteringStroke
			{
				Position = current.P[0],
				IsSegmentStart = true,
				IncomingTangent = GetEndTangent(previous),
				OutgoingTangent = GetStartTangent(current)
			};
			sampling.CurrentContour.Add(start);
			float length = EstimateCurveLength(current);
			int steps = Math.Max(1, (int)MathF.Ceiling(length / sampling.SampleSpacing));
			for (int step = 1; step < steps; step++)
			{
				sampling.CurrentContour.Add(new LetteringStroke
				{
					Position = EvaluateCurve(current, (float)step / (float)steps)
				});
			}
		}
		float distance = 0f;
		for (int pointIndex = 0; pointIndex < sampling.CurrentContour.Count; pointIndex++)
		{
			if (pointIndex > 0)
			{
				distance += Distance(sampling.CurrentContour[pointIndex - 1].Position, sampling.CurrentContour[pointIndex].Position);
			}
			sampling.CurrentContour[pointIndex].DistanceAlongContour = distance;
		}
		sampling.Contours.Add(sampling.CurrentContour);
		sampling.Segments.Clear();
	}
}
