using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class LetteringGlyphPaths
{
	[StructLayout(LayoutKind.Auto)]
	internal struct LetteringOutline
	{
		public List<SKPoint> Points;
	}

	public const float DefaultStrokeWidth = 0.19f;

	private static readonly Dictionary<char, string[]> GlyphDefinitions = new Dictionary<char, string[]>
	{
		['A'] = new string[3]
		{
			"0.06,1 0.32,0.02 pb",
			"0.58,1 0.32,0.02 pb",
			"0.17,0.66 0.47,0.66 bb 0.8"
		},
		['B'] = new string[3]
		{
			"| 0.085 TL ML BL",
			"0.085,0.085 0.36,0.085 0.50,0.20 0.50,0.37 0.38,0.48 0.085,0.48 bb ~",
			"0.085,0.48 0.42,0.48 0.57,0.61 0.57,0.80 0.44,0.915 0.085,0.915 bb ~"
		},
		['C'] = new string[2]
		{
			"0.54,0.26 0.33,0.03 0.085,0.26 0.085,0.74 0.33,0.97 0.54,0.74 pp",
			"^ 0,0.5 -0.07,0"
		},
		['D'] = new string[2]
		{
			"| 0.085 TL ML BL",
			"0.085,0.085 0.34,0.085 0.57,0.26 0.57,0.74 0.34,0.915 0.085,0.915 bb ~"
		},
		['E'] = new string[4]
		{
			"| 0.085 TL ML BL",
			"0.085,0.085 0.50,0.085 bw",
			"0.085,0.5 0.40,0.5 bp",
			"0.085,0.915 0.52,0.915 bw"
		},
		['F'] = new string[3]
		{
			"| 0.085 TL ML BL BR",
			"0.085,0.085 0.51,0.085 bw",
			"0.085,0.5 0.41,0.5 bp"
		},
		['G'] = new string[2]
		{
			"0.54,0.26 0.33,0.03 0.085,0.26 0.085,0.74 0.33,0.97 0.56,0.77 0.56,0.57 0.41,0.57 pp",
			"^ 0,0.5 -0.07,0"
		},
		['H'] = new string[3]
		{
			"| 0.085 TL ML BL",
			"| 0.555 TR MR BR",
			"0.085,0.5 0.555,0.5 bb 0.85"
		},
		['I'] = new string[1] { "| 0.17 TL TR ML MR BL BR" },
		['J'] = new string[3]
		{
			"0.43,0 0.43,0.66! 0.43,0.88 0.30,0.96 0.15,0.93 0.05,0.72 p< ~",
			"^ 0.335,0.10 -0.11,-0.03",
			"^ 0.525,0.10 0.11,-0.03"
		},
		['K'] = new string[3]
		{
			"| 0.085 TL ML BL",
			"0.12,0.57 0.33,0.38 0.52,0.02 bp ~",
			"0.22,0.46 0.43,0.68 0.60,1 bp ~"
		},
		['L'] = new string[2]
		{
			"| 0.085 TL TR ML BL",
			"0.085,0.915 0.50,0.915 bw"
		},
		['M'] = new string[3]
		{
			"| 0.085 TL ML BL BR",
			"| 0.755 TR MR BL BR",
			"0.085,0.04 0.42,0.68 0.755,0.04 bb 0.85"
		},
		['N'] = new string[3]
		{
			"| 0.085 TL ML BL BR",
			"| 0.575 TL TR MR BR",
			"0.085,0.04 0.575,0.96 bb 0.9"
		},
		['O'] = new string[3]
		{
			"0.33,0.03 0.575,0.26 0.575,0.74 0.33,0.97 0.085,0.74 0.085,0.26 o",
			"^ 0,0.5 -0.07,0",
			"^ 0.66,0.5 0.07,0"
		},
		['P'] = new string[2]
		{
			"| 0.085 TL ML BL BR",
			"0.085,0.085 0.39,0.085 0.54,0.22 0.54,0.43 0.42,0.55 0.085,0.55 bb"
		},
		['Q'] = new string[4]
		{
			"0.33,0.03 0.575,0.26 0.575,0.74 0.33,0.97 0.085,0.74 0.085,0.26 o",
			"0.34,0.70 0.63,1.06 bp 0.85",
			"^ 0,0.5 -0.07,0",
			"^ 0.66,0.5 0.07,0"
		},
		['R'] = new string[3]
		{
			"| 0.085 TL ML BL BR",
			"0.085,0.085 0.39,0.085 0.54,0.22 0.54,0.41 0.42,0.53 0.085,0.53 bb",
			"0.30,0.53 0.47,0.70 0.61,1 bp ~"
		},
		['S'] = new string[3]
		{
			"0.54,0.24 0.44,0.07 0.20,0.05 0.085,0.22 0.12,0.40 0.31,0.50 0.50,0.60 0.535,0.78 0.42,0.95 0.18,0.93 0.08,0.76 pp ~",
			"^ 0.30,-0.02 0,-0.07",
			"^ 0.32,1.02 0,0.07"
		},
		['T'] = new string[2]
		{
			"0,0.085 0.62,0.085 ww",
			"| 0.31 BL BR"
		},
		['U'] = new string[3]
		{
			"0.085,0 0.085,0.74 0.33,0.97 0.575,0.74 0.575,0 pp",
			"^ 0,0.11 -0.08,-0.04",
			"^ 0.66,0.11 0.08,-0.04"
		},
		['V'] = new string[1] { "0.06,0 0.32,0.98 0.58,0 pp" },
		['W'] = new string[1] { "0.06,0 0.25,0.98 0.44,0.24 0.63,0.98 0.82,0 pp" },
		['X'] = new string[2]
		{
			"0.07,0 0.57,1 pp",
			"0.57,0 0.07,1 pp"
		},
		['Y'] = new string[5]
		{
			"0.06,0 0.32,0.54 pb",
			"0.58,0 0.32,0.54 pb",
			"0.32,0.50 0.32,1 bp",
			"^ 0.235,0.89 -0.08,0.04",
			"^ 0.405,0.89 0.08,0.04"
		},
		['Z'] = new string[1] { "0.03,0.085 0.54,0.085 0.09,0.915 0.60,0.915 ww" },
		['0'] = new string[1] { "0.29,0.03 0.50,0.24 0.50,0.76 0.29,0.97 0.085,0.76 0.085,0.24 o 0.82" },
		['1'] = new string[2]
		{
			"| 0.27 BL BR",
			"0.27,0.06 0.06,0.30 bp 0.85"
		},
		['2'] = new string[1] { "0.085,0.28 0.11,0.10 0.31,0.03 0.52,0.10 0.53,0.36 0.085,0.915! 0.57,0.915 pw ~ 0.9" },
		['3'] = new string[2]
		{
			"0.085,0.23 0.29,0.03 0.52,0.23 0.52,0.36 0.38,0.49 0.22,0.49 pp 0.85",
			"0.38,0.49 0.54,0.63 0.54,0.76 0.30,0.97 0.085,0.77 bp 0.85"
		},
		['4'] = new string[2]
		{
			"| 0.44 BL BR",
			"0.44,0.04 0.07,0.66 0.62,0.66 bw 0.85"
		},
		['5'] = new string[1] { "0.52,0.085 0.10,0.085 0.10,0.45 0.38,0.45 0.54,0.60 0.54,0.76 0.30,0.97 0.085,0.77 wp 0.9" },
		['6'] = new string[1] { "0.52,0.20 0.31,0.03 0.085,0.26 0.085,0.76 0.31,0.97 0.56,0.78 0.56,0.60 0.38,0.43 0.085,0.52 pb 0.82" },
		['7'] = new string[1] { "0.03,0.085 0.54,0.085 0.22,1 wp" },
		['8'] = new string[2]
		{
			"0.31,0.02 0.52,0.14 0.52,0.36 0.31,0.50 0.10,0.36 0.10,0.14 o 0.72",
			"0.31,0.50 0.57,0.64 0.57,0.86 0.31,0.98 0.05,0.86 0.05,0.64 o 0.72"
		},
		['9'] = new string[1] { "0.10,0.80 0.31,0.97 0.535,0.74 0.535,0.24 0.31,0.03 0.06,0.22 0.06,0.40 0.24,0.57 0.535,0.48 pb 0.82" },
		['-'] = new string[1] { "0.05,0.52 0.40,0.52 pp" },
		['.'] = new string[1] { "0.12,0.80 0.12,0.96 pp 1.2" },
		['!'] = new string[2]
		{
			"0.12,0 0.12,0.66 pp",
			"0.12,0.84 0.12,0.96 pp 1.1"
		}
	};

	public static bool HasGlyph(char character)
	{
		return GlyphDefinitions.ContainsKey(character);
	}

	public static SKPath? BuildGlyphPath(char character, bool isFirst = false, bool isLast = false, bool omitMiddleSpurs = false)
	{
		if (!GlyphDefinitions.TryGetValue(character, out string[]? commands))
		{
			return null;
		}
		SKPath? glyph = null;
		foreach (string command in ExpandStrokeCommands(commands, isFirst, isLast, omitMiddleSpurs))
		{
			using SKPath stroke = BuildStrokePath(command);
			if (glyph == null)
			{
				glyph = new SKPath(stroke);
				continue;
			}
			SKPath? combined = glyph.Op(stroke, SKPathOp.Union);
			if (combined == null)
			{
				using var merged = new SKPathBuilder(glyph);
				merged.AddPath(stroke);
				combined = merged.Detach();
			}
			glyph.Dispose();
			glyph = combined;
		}
		if (glyph == null)
		{
			return null;
		}
		var alignLeft = SKMatrix.CreateTranslation(0f - glyph.TightBounds.Left, 0f);
		glyph.Transform(in alignLeft);
		return glyph;
	}

	private static IEnumerable<string> ExpandStrokeCommands(string[] commands, bool isFirst, bool isLast, bool omitMiddleSpurs)
	{
		foreach (string command in commands)
		{
			if (!command.StartsWith("| "))
			{
				yield return command;
				continue;
			}
			string[] tokens = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
			float stemX = ParseCoordinate(tokens[1]);
			yield return FormatCoordinate(stemX) + ",0 " + FormatCoordinate(stemX) + ",1 pp";
			foreach (string spur in tokens.Skip(2))
			{
				bool onLeft = spur[1] == 'L';
				bool isMiddle = spur[0] == 'M';
				if (isMiddle ? omitMiddleSpurs : (onLeft ? isFirst : isLast))
				{
					continue;
				}
				float edgeX = onLeft ? stemX - 0.095f : stemX + 0.095f;
				float direction = onLeft ? -1f : 1f;
				yield return spur[0] switch
				{
					'T' => $"^ {FormatCoordinate(edgeX)},0.10 {FormatCoordinate(direction * 0.11f)},-0.03",
					'M' => $"^ {FormatCoordinate(edgeX)},0.55 {FormatCoordinate(direction * 0.07f)},0",
					_ => $"^ {FormatCoordinate(edgeX)},0.90 {FormatCoordinate(direction * 0.11f)},0.03"
				};
			}
		}
	}

	private static float ParseCoordinate(string coordinate)
	{
		return float.Parse(coordinate, CultureInfo.InvariantCulture);
	}

	private static SKPoint ParsePoint(string pair)
	{
		int comma = pair.IndexOf(',');
		return new SKPoint(ParseCoordinate(pair.Substring(0, comma)), ParseCoordinate(pair.Substring(comma + 1)));
	}

	private static SKPath BuildStrokePath(string command)
	{
		string[] tokens = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		using var builder = new SKPathBuilder
		{
			FillType = SKPathFillType.Winding
		};
		if (tokens[0] == "^")
		{
			SKPoint anchor = ParsePoint(tokens[1]);
			SKPoint offset = ParsePoint(tokens[2]);
			float length = MathF.Sqrt(offset.X * offset.X + offset.Y * offset.Y);
			SKPoint direction = new SKPoint(offset.X / length, offset.Y / length);
			SKPoint baseAxis = ((Math.Abs(direction.X) > Math.Abs(direction.Y)) ? new SKPoint(0f, 1f) : new SKPoint(1f, 0f));
			builder.MoveTo(anchor.X - baseAxis.X * 0.075f - direction.X * 0.03f, anchor.Y - baseAxis.Y * 0.075f - direction.Y * 0.03f);
			builder.LineTo(anchor.X + offset.X, anchor.Y + offset.Y);
			builder.LineTo(anchor.X + baseAxis.X * 0.075f - direction.X * 0.03f, anchor.Y + baseAxis.Y * 0.075f - direction.Y * 0.03f);
			builder.Close();
			return builder.Detach();
		}
		var outline = new LetteringOutline { Points = new List<SKPoint>() };
		string capKinds = "bb";
		float strokeWidth = DefaultStrokeWidth;
		bool closed = false;
		bool smooth = false;
		List<bool> sharpCorners = new List<bool>();
		foreach (string token in tokens)
		{
			if (token.Contains(','))
			{
				sharpCorners.Add(token.EndsWith('!'));
				outline.Points.Add(ParsePoint(token.TrimEnd('!')));
			}
			else if (token == "o")
			{
				closed = true;
			}
			else if (token == "~")
			{
				smooth = true;
			}
			else if (char.IsDigit(token[0]))
			{
				strokeWidth = DefaultStrokeWidth * ParseCoordinate(token);
			}
			else
			{
				capKinds = token;
			}
		}
		if (smooth && !closed)
		{
			outline.Points = SmoothStrokePoints(outline.Points, sharpCorners);
		}
		float halfWidth = strokeWidth / 2f;
		int count = outline.Points.Count;
		SKPoint[] leftEdge = new SKPoint[count];
		SKPoint[] rightEdge = new SKPoint[count];
		for (int index = 0; index < count; index++)
		{
			SKPoint incoming;
			SKPoint outgoing;
			if (closed)
			{
				incoming = GetSegmentDirection((index - 1 + count) % count, index, ref outline);
				outgoing = GetSegmentDirection(index, (index + 1) % count, ref outline);
			}
			else
			{
				incoming = ((index > 0) ? GetSegmentDirection(index - 1, index, ref outline) : GetSegmentDirection(0, 1, ref outline));
				outgoing = ((index < count - 1) ? GetSegmentDirection(index, index + 1, ref outline) : incoming);
			}
			SKPoint incomingNormal = new SKPoint(incoming.Y, 0f - incoming.X);
			SKPoint outgoingNormal = new SKPoint(outgoing.Y, 0f - outgoing.X);
			SKPoint bisector = new SKPoint(incomingNormal.X + outgoingNormal.X, incomingNormal.Y + outgoingNormal.Y);
			float bisectorLength = MathF.Sqrt(bisector.X * bisector.X + bisector.Y * bisector.Y);
			if (bisectorLength < 0.0001f)
			{
				bisector = incomingNormal;
				bisectorLength = 1f;
			}
			bisector = new SKPoint(bisector.X / bisectorLength, bisector.Y / bisectorLength);
			float miterLength = halfWidth / Math.Max(0.28f, bisector.X * incomingNormal.X + bisector.Y * incomingNormal.Y);
			leftEdge[index] = new SKPoint(outline.Points[index].X + bisector.X * miterLength, outline.Points[index].Y + bisector.Y * miterLength);
			rightEdge[index] = new SKPoint(outline.Points[index].X - bisector.X * miterLength, outline.Points[index].Y - bisector.Y * miterLength);
		}
		if (closed)
		{
			builder.MoveTo(leftEdge[0]);
			for (int index = 1; index < count; index++)
			{
				builder.LineTo(leftEdge[index]);
			}
			builder.Close();
			builder.MoveTo(rightEdge[count - 1]);
			for (int index = count - 2; index >= 0; index--)
			{
				builder.LineTo(rightEdge[index]);
			}
			builder.Close();
			builder.FillType = SKPathFillType.EvenOdd;
			return builder.Detach();
		}
		List<SKPoint> boundary = new List<SKPoint>();
		SKPoint startDirection = GetSegmentDirection(1, 0, ref outline);
		AppendStrokeCap(boundary, capKinds[0], outline.Points[0], startDirection, rightEdge[0], leftEdge[0], strokeWidth);
		for (int index = 1; index < count - 1; index++)
		{
			boundary.Add(leftEdge[index]);
		}
		SKPoint endDirection = GetSegmentDirection(count - 2, count - 1, ref outline);
		AppendStrokeCap(boundary, capKinds[1], outline.Points[count - 1], endDirection, leftEdge[count - 1], rightEdge[count - 1], strokeWidth);
		for (int index = count - 2; index >= 1; index--)
		{
			boundary.Add(rightEdge[index]);
		}
		builder.MoveTo(boundary[0]);
		for (int index = 1; index < boundary.Count; index++)
		{
			builder.LineTo(boundary[index]);
		}
		builder.Close();
		return builder.Detach();
	}

	private static List<SKPoint> SmoothStrokePoints(List<SKPoint> points, List<bool> sharpCorners)
	{
		List<SKPoint> smoothed = new List<SKPoint>();
		int start = 0;
		for (int index = 1; index < points.Count; index++)
		{
			if (index < points.Count - 1 && !sharpCorners[index])
			{
				continue;
			}
			List<SKPoint> section = points.GetRange(start, index - start + 1);
			for (int pass = 0; pass < 3; pass++)
			{
				if (section.Count <= 2)
				{
					break;
				}
				List<SKPoint> refined = new List<SKPoint> { section[0] };
				for (int segment = 0; segment < section.Count - 1; segment++)
				{
					SKPoint fromPoint = section[segment];
					SKPoint toPoint = section[segment + 1];
					if (segment > 0)
					{
						refined.Add(new SKPoint(fromPoint.X * 0.75f + toPoint.X * 0.25f, fromPoint.Y * 0.75f + toPoint.Y * 0.25f));
					}
					if (segment < section.Count - 2)
					{
						refined.Add(new SKPoint(fromPoint.X * 0.25f + toPoint.X * 0.75f, fromPoint.Y * 0.25f + toPoint.Y * 0.75f));
					}
				}
				refined.Add(section[^1]);
				section = refined;
			}
			if (smoothed.Count > 0)
			{
				section.RemoveAt(0);
			}
			smoothed.AddRange(section);
			start = index;
		}
		return smoothed;
	}

	private static void AppendStrokeCap(List<SKPoint> boundary, char capKind, SKPoint center, SKPoint direction, SKPoint firstEdge, SKPoint secondEdge, float strokeWidth)
	{
		SKPoint firstOffset = new SKPoint(firstEdge.X - center.X, firstEdge.Y - center.Y);
		SKPoint secondOffset = new SKPoint(secondEdge.X - center.X, secondEdge.Y - center.Y);
		switch (capKind)
		{
			case 'p':
				boundary.Add(firstEdge);
				boundary.Add(OffsetPoint(center, direction, strokeWidth * 0.8f));
				boundary.Add(secondEdge);
				break;
			case '<':
			case '>':
				{
					bool firstPrecedesSecond = firstOffset.X + firstOffset.Y * 0.999f < secondOffset.X + secondOffset.Y * 0.999f;
					bool extendFirst = capKind == '<' ? firstPrecedesSecond : !firstPrecedesSecond;
					boundary.Add(extendFirst ? OffsetPoint(firstEdge, direction, strokeWidth * 0.85f) : firstEdge);
					boundary.Add(extendFirst ? secondEdge : OffsetPoint(secondEdge, direction, strokeWidth * 0.85f));
					break;
				}
			case 'w':
				boundary.Add(OffsetPoint(firstEdge, direction, (0f - strokeWidth) * 1.1f));
				boundary.Add(OffsetPoint(OffsetPoint(firstEdge, firstOffset, 0.9f), direction, strokeWidth * 0.12f));
				boundary.Add(OffsetPoint(OffsetPoint(secondEdge, secondOffset, 0.9f), direction, strokeWidth * 0.12f));
				boundary.Add(OffsetPoint(secondEdge, direction, (0f - strokeWidth) * 1.1f));
				break;
			default:
				boundary.Add(firstEdge);
				boundary.Add(secondEdge);
				break;
		}
	}

	internal static string FormatCoordinate(float coordinate)
	{
		return coordinate.ToString("0.###", CultureInfo.InvariantCulture);
	}

	internal static SKPoint GetSegmentDirection(int fromIndex, int toIndex, ref LetteringOutline outline)
	{
		SKPoint start = outline.Points[fromIndex];
		SKPoint end = outline.Points[toIndex];
		SKPoint delta = new SKPoint(end.X - start.X, end.Y - start.Y);
		float length = MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
		return new SKPoint(delta.X / length, delta.Y / length);
	}

	internal static SKPoint OffsetPoint(SKPoint point, SKPoint direction, float scale)
	{
		return new SKPoint(point.X + direction.X * scale, point.Y + direction.Y * scale);
	}
}
