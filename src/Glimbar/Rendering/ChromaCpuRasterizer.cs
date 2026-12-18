using System;
using System.Numerics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

// Skia's raster runtime-effect path evaluates the Chroma shader in scalar math with many
// trig calls per pixel. The liquid is smooth enough to sample on a grid and interpolate,
// while the remaining shading runs eight pixels at a time through System.Numerics.Vector.
internal sealed class ChromaCpuRasterizer
{
	private const int LiquidGridStep = 4;
	private const float LiquidStep = 0.03f;
	private static readonly int LaneCount = Vector<float>.Count;
	private static readonly Vector<float> LaneOffsets = CreateLaneOffsets(LaneCount);
	private static readonly Vector<int> LowHalfMask = CreateLowHalfMask(LaneCount);
	private static readonly Vector<float> Step4Tx = CreateStep4Tx(LaneCount);
	private static readonly Vector<float> Step4Tx2 = Step4Tx * Step4Tx;
	private static readonly Vector<float> Step4Tx3 = Step4Tx2 * Step4Tx;

	private readonly record struct GridKey(
		float OriginX, float OriginY, float SampleScale, int Width, int Height,
		float Scale, float Time, int GridStep);

	private float[] _h = [];
	private float[] _sx = [];
	private float[] _sy = [];
	private float[] _rowH = [];
	private float[] _rowSx = [];
	private float[] _rowSy = [];
	private float[] _sampleH = [];
	private float[] _sampleSx = [];
	private float[] _sampleSy = [];
	private int _columns;
	private GridKey? _gridKey;

	public unsafe void RenderOpaque(
		ChromaFinish finish, SKRect rect, float radius, float scale, float rimWidth,
		float flare, float edge, IslandSide side, ChromaPart part, float time,
		float originX, float originY, float sampleScale,
		int width, int height, nint destination, int stride)
	{
		if (width <= 0 || height <= 0 || destination == 0 || stride < width * 4)
			return;

		int gridStep = Math.Max(1, (int)MathF.Round(LiquidGridStep / MathF.Max(0.01f, sampleScale)));
		if (part != ChromaPart.Edge)
			EnsureGrid(scale, time, originX, originY, sampleScale, width, height, gridStep);

		var c = new ShadeContext(rect, radius, scale, MathF.Max(1f, rimWidth),
			flare, edge, side, finish.Light, finish.Hold, part);
		byte* target = (byte*)destination;
		int lanes = LaneCount;
		bool fastStep4 = part != ChromaPart.Edge && gridStep == LiquidGridStep && lanes == 8;
		float pixelScale = sampleScale;

		for (int y = 0; y < height; y++)
		{
			float py = originY + (y + 0.5f) * pixelScale;
			if (part != ChromaPart.Edge)
			{
				PrepareRow(y, gridStep);
				if (!fastStep4)
					FillRowSamples(width, gridStep);
			}
			byte* row = target + y * stride;
			int x = 0;
			for (; x + lanes <= width; x += lanes)
			{
				Vector<float> vx = new Vector<float>(originX + (x + 0.5f) * pixelScale) + LaneOffsets * new Vector<float>(pixelScale);
				Vector<float> vy = new(py);
				if (part == ChromaPart.Edge)
				{
					(Vector<float> er, Vector<float> eg, Vector<float> eb, Vector<float> ea) = ShadeEdge(c, vx, vy);
					PackEdge(row + x * 4, er, eg, eb, ea);
					continue;
				}

				Vector<float> vh, vsx, vsy;
				if (fastStep4)
				{
					int k = x / LiquidGridStep + 2;
					vh = CatmullFast(_rowH, k, LowHalfMask, Step4Tx, Step4Tx2, Step4Tx3);
					vsx = CatmullFast(_rowSx, k, LowHalfMask, Step4Tx, Step4Tx2, Step4Tx3);
					vsy = CatmullFast(_rowSy, k, LowHalfMask, Step4Tx, Step4Tx2, Step4Tx3);
				}
				else
				{
					vh = new(_sampleH, x);
					vsx = new(_sampleSx, x);
					vsy = new(_sampleSy, x);
				}
				(Vector<float> r, Vector<float> g, Vector<float> b) = Shade(c, vx, vy, vh, vsx, vsy);
				PackOpaque(row + x * 4, r, g, b);
			}
			for (; x < width; x++)
			{
				float px = originX + (x + 0.5f) * pixelScale;
				if (part == ChromaPart.Edge)
				{
					ShadeEdgeScalar(c, px, py, out float r, out float g, out float b, out float a);
					PackEdgeScalar(row + x * 4, r, g, b, a);
				}
				else
				{
					float h = SampleHorizontal(_rowH, x, gridStep);
					float sx = SampleHorizontal(_rowSx, x, gridStep);
					float sy = SampleHorizontal(_rowSy, x, gridStep);
					ShadeScalar(c, px, py, h, sx, sy, out float r, out float g, out float b);
					PackOpaqueScalar(row + x * 4, r, g, b);
				}
			}
		}
	}

	private void EnsureGrid(float scale, float time,
		float originX, float originY, float sampleScale, int width, int height, int gridStep)
	{
		var key = new GridKey(originX, originY, sampleScale, width, height, scale, time, gridStep);
		if (_gridKey == key)
			return;
		_gridKey = key;
		int columns = (int)MathF.Ceiling(width / (float)gridStep) + 5;
		int rows = (int)MathF.Ceiling(height / (float)gridStep) + 5;
		if (_h.Length < columns * rows)
		{
			int size = columns * rows;
			_h = new float[size];
			_sx = new float[size];
			_sy = new float[size];
		}
		if (_rowH.Length < columns)
		{
			_rowH = new float[columns];
			_rowSx = new float[columns];
			_rowSy = new float[columns];
		}
		if (_sampleH.Length < width)
		{
			_sampleH = new float[width];
			_sampleSx = new float[width];
			_sampleSy = new float[width];
		}
		_columns = columns;
		float invScale = 1f / (58f * scale);
		for (int j = 0; j < rows; j++)
		{
			float py = originY + ((j - 2) * gridStep + 0.5f) * sampleScale;
			for (int i = 0; i < columns; i++)
			{
				float px = originX + ((i - 2) * gridStep + 0.5f) * sampleScale;
				LiquidSlopeShared(px * invScale, py * invScale, time, out float h, out float sx, out float sy);
				int index = j * columns + i;
				_h[index] = h;
				_sx[index] = sx;
				_sy[index] = sy;
			}
		}
	}

	private void PrepareRow(int y, int gridStep)
	{
		float gy = y / (float)gridStep + 2f;
		int iy = (int)MathF.Floor(gy);
		float t = gy - iy;
		float t2 = t * t;
		float t3 = t2 * t;
		int r0 = (iy - 1) * _columns;
		int r1 = iy * _columns;
		int r2 = (iy + 1) * _columns;
		int r3 = (iy + 2) * _columns;
		for (int i = 0; i < _columns; i++)
		{
			_rowH[i] = Catmull(_h[r0 + i], _h[r1 + i], _h[r2 + i], _h[r3 + i], t, t2, t3);
			_rowSx[i] = Catmull(_sx[r0 + i], _sx[r1 + i], _sx[r2 + i], _sx[r3 + i], t, t2, t3);
			_rowSy[i] = Catmull(_sy[r0 + i], _sy[r1 + i], _sy[r2 + i], _sy[r3 + i], t, t2, t3);
		}
	}

	private void FillRowSamples(int width, int gridStep)
	{
		for (int x = 0; x < width; x++)
		{
			_sampleH[x] = SampleHorizontal(_rowH, x, gridStep);
			_sampleSx[x] = SampleHorizontal(_rowSx, x, gridStep);
			_sampleSy[x] = SampleHorizontal(_rowSy, x, gridStep);
		}
	}

	private static float SampleHorizontal(float[] row, int x, int gridStep)
	{
		float gx = x / (float)gridStep + 2f;
		int ix = (int)MathF.Floor(gx);
		float t = gx - ix;
		float t2 = t * t;
		float t3 = t2 * t;
		return Catmull(row[ix - 1], row[ix], row[ix + 1], row[ix + 2], t, t2, t3);
	}

	private static float Catmull(float p0, float p1, float p2, float p3, float t, float t2, float t3)
	{
		return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
			(-p0 + 3f * p1 - 3f * p2 + p3) * t3);
	}

	private static Vector<float> CatmullFast(float[] row, int k, Vector<int> lowMask,
		Vector<float> t, Vector<float> t2, Vector<float> t3)
	{
		Vector<float> p0 = Vector.ConditionalSelect(lowMask, new Vector<float>(row[k - 1]), new Vector<float>(row[k]));
		Vector<float> p1 = Vector.ConditionalSelect(lowMask, new Vector<float>(row[k]), new Vector<float>(row[k + 1]));
		Vector<float> p2 = Vector.ConditionalSelect(lowMask, new Vector<float>(row[k + 1]), new Vector<float>(row[k + 2]));
		Vector<float> p3 = Vector.ConditionalSelect(lowMask, new Vector<float>(row[k + 2]), new Vector<float>(row[k + 3]));
		return new Vector<float>(0.5f) * (new Vector<float>(2f) * p1 + (-p0 + p2) * t +
			(new Vector<float>(2f) * p0 - new Vector<float>(5f) * p1 + new Vector<float>(4f) * p2 - p3) * t2 +
			(-p0 + new Vector<float>(3f) * p1 - new Vector<float>(3f) * p2 + p3) * t3);
	}

	private static Vector<float> CreateLaneOffsets(int lanes)
	{
		float[] values = new float[lanes];
		for (int i = 0; i < lanes; i++) values[i] = i;
		return new Vector<float>(values);
	}

	private static Vector<int> CreateLowHalfMask(int lanes)
	{
		int[] values = new int[lanes];
		int half = lanes / 2;
		for (int i = 0; i < lanes; i++) values[i] = i < half ? -1 : 0;
		return new Vector<int>(values);
	}

	private static Vector<float> CreateStep4Tx(int lanes)
	{
		float[] values = new float[lanes];
		for (int i = 0; i < lanes; i++) values[i] = (i & 3) * 0.25f;
		return new Vector<float>(values);
	}

	private readonly record struct ShadeContext(
		SKRect Rect, float Radius, float Scale, float Rim, float Flare, float Edge,
		IslandSide Side, float Light, float Hold, ChromaPart Part)
	{
		public float Left => Rect.Left;
		public float Top => Rect.Top;
		public float Right => Rect.Right;
		public float Bottom => Rect.Bottom;
	}

	private static unsafe void PackOpaque(byte* destination, Vector<float> r, Vector<float> g, Vector<float> b)
	{
		for (int i = 0; i < Vector<float>.Count; i++)
			PackOpaqueScalar(destination + i * 4, r[i], g[i], b[i]);
	}

	private static unsafe void PackOpaqueScalar(byte* destination, float r, float g, float b)
	{
		destination[0] = ToByte(b);
		destination[1] = ToByte(g);
		destination[2] = ToByte(r);
		destination[3] = 255;
	}

	private static unsafe void PackEdge(byte* destination, Vector<float> r, Vector<float> g, Vector<float> b, Vector<float> a)
	{
		for (int i = 0; i < Vector<float>.Count; i++)
			PackEdgeScalar(destination + i * 4, r[i], g[i], b[i], a[i]);
	}

	private static unsafe void PackEdgeScalar(byte* destination, float r, float g, float b, float a)
	{
		destination[0] = ToByte(b);
		destination[1] = ToByte(g);
		destination[2] = ToByte(r);
		destination[3] = ToByte(a);
	}

	private static byte ToByte(float value) => (byte)Math.Clamp((int)(Math.Clamp(value, 0f, 1f) * 255f + 0.5f), 0, 255);

	private static (Vector<float> R, Vector<float> G, Vector<float> B) Shade(
		ShadeContext c, Vector<float> x, Vector<float> y, Vector<float> h, Vector<float> sx, Vector<float> sy)
	{
		Vector<float> zero = Vector<float>.Zero, one = Vector<float>.One;
		(Vector<float> d, Vector<float> gx, Vector<float> gy) = SdfAndGradient(c, x, y);
		Vector<float> inside = Vector.Max(-d, zero);
		Vector<float> u = one - Clamp(inside / new Vector<float>(c.Rim), zero, one);
		Vector<float> line = zero, shade = zero;
		if (c.Part != ChromaPart.Flow)
		{
			Vector<float> lit = new Vector<float>(0.5f) -
				new Vector<float>(0.5f) * (gx * new Vector<float>(0.4472136f) + gy * new Vector<float>(0.8944272f));
			line = Smooth(0.55f, 0.80f, u) * (one - Smooth(0.86f, 1f, u)) *
				(new Vector<float>(0.16f) + new Vector<float>(0.55f) * lit +
				(new Vector<float>(0.09f) + new Vector<float>(0.10f) * lit) * new Vector<float>(c.Light));
			shade = Smooth(0.80f, 1f, u) *
				(new Vector<float>(0.25f) + (new Vector<float>(0.38f) * (one - lit) - new Vector<float>(0.25f)) * new Vector<float>(c.Light));
		}

		Vector<float> nx = -sx * new Vector<float>(0.62f) * (one - new Vector<float>(0.6f) * u) +
			gx * new Vector<float>(1.9f) * u * u;
		Vector<float> ny = -sy * new Vector<float>(0.62f) * (one - new Vector<float>(0.6f) * u) +
			gy * new Vector<float>(1.9f) * u * u;
		Vector<float> inv = one / Vector.SquareRoot(nx * nx + ny * ny + one);
		nx *= inv;
		ny *= inv;
		Vector<float> nz = inv;
		Vector<float> rx = new Vector<float>(2f) * nz * nx;
		Vector<float> ry = new Vector<float>(2f) * nz * ny;
		(Vector<float> rr, Vector<float> rg, Vector<float> rb) = Room(rx, -ry, c.Light);
		Vector<float> glow = rr * new Vector<float>(0.2126f) + rg * new Vector<float>(0.7152f) + rb * new Vector<float>(0.0722f);
		Vector<float> face = Smooth(1f, 0.35f, u);
		Vector<float> invK = one / (one + glow * new Vector<float>(c.Hold));
		Vector<float> invS = one / (one + (one - glow) * new Vector<float>(c.Hold));
		Vector<float> kkr = rr * invK, kkg = rg * invK, kkb = rb * invK;
		Vector<float> ssr = one - (one - rr) * invS, ssg = one - (one - rg) * invS, ssb = one - (one - rb) * invS;
		Vector<float> light = new(c.Light);
		Vector<float> cr = rr + ((kkr + (ssr - kkr) * light) - rr) * face;
		Vector<float> cg = rg + ((kkg + (ssg - kkg) * light) - rg) * face;
		Vector<float> cb = rb + ((kkb + (ssb - kkb) * light) - rb) * face;
		Vector<float> calm = one / (one + face * new Vector<float>(MathF.Max(c.Hold - 2.6f, 0f)));
		Vector<float> swell = one + new Vector<float>(0.10f) * h *
			(one + (new Vector<float>(0.8f) * calm - one) * light);
		cr *= swell; cg *= swell; cb *= swell;
		cr += (one - cr) * line; cg += (one - cg) * line; cb += (one - cb) * line;
		cr *= one - shade; cg *= one - shade; cb *= one - shade;
		Vector<float> nh = Vector.Max(
			nx * new Vector<float>(-0.2720533f) + ny * new Vector<float>(-0.4016024f) + nz * new Vector<float>(0.8744495f),
			zero);
		Vector<float> nh2 = nh * nh, nh4 = nh2 * nh2, nh8 = nh4 * nh4, nh16 = nh8 * nh8;
		Vector<float> p24 = nh16 * nh8;
		Vector<float> nh32 = nh16 * nh16, nh64 = nh32 * nh32, nh128 = nh64 * nh64;
		Vector<float> p220 = nh128 * nh64 * nh16 * nh8 * nh4;
		Vector<float> spec = (p220 * new Vector<float>(0.9f) + p24 * new Vector<float>(0.06f)) *
			(one - new Vector<float>(0.55f) * face) * calm;
		return (Clamp(cr + spec, zero, one), Clamp(cg + spec, zero, one), Clamp(cb + spec, zero, one));
	}

	private static (Vector<float> R, Vector<float> G, Vector<float> B, Vector<float> A) ShadeEdge(
		ShadeContext c, Vector<float> x, Vector<float> y)
	{
		Vector<float> zero = Vector<float>.Zero, one = Vector<float>.One;
		(Vector<float> d, Vector<float> gx, Vector<float> gy) = SdfAndGradient(c, x, y);
		Vector<float> inside = Vector.Max(-d, zero);
		Vector<float> u = one - Clamp(inside / new Vector<float>(c.Rim), zero, one);
		Vector<float> lit = new Vector<float>(0.5f) -
			new Vector<float>(0.5f) * (gx * new Vector<float>(0.4472136f) + gy * new Vector<float>(0.8944272f));
		Vector<float> line = Smooth(0.55f, 0.80f, u) * (one - Smooth(0.86f, 1f, u)) *
			(new Vector<float>(0.16f) + new Vector<float>(0.55f) * lit +
			(new Vector<float>(0.09f) + new Vector<float>(0.10f) * lit) * new Vector<float>(c.Light));
		Vector<float> shade = Smooth(0.80f, 1f, u) *
			(new Vector<float>(0.25f) + (new Vector<float>(0.38f) * (one - lit) - new Vector<float>(0.25f)) * new Vector<float>(c.Light));
		Vector<float> color = line * (one - shade);
		Vector<float> alpha = one - (one - line) * (one - shade);
		return (color, color, color, alpha);
	}

	private static (Vector<float> D, Vector<float> Gx, Vector<float> Gy) SdfAndGradient(
		ShadeContext c, Vector<float> x, Vector<float> y)
	{
		Vector<float> zero = Vector<float>.Zero, one = Vector<float>.One;
		if (c.Flare > 0f)
		{
			Vector<float> fd = Sdf(c, x, y);
			Vector<float> fgx = (Sdf(c, x + one, y) - Sdf(c, x - one, y)) * new Vector<float>(0.5f);
			Vector<float> fgy = (Sdf(c, x, y + one) - Sdf(c, x, y - one)) * new Vector<float>(0.5f);
			Vector<float> gl = Vector.SquareRoot(fgx * fgx + fgy * fgy);
			Vector<int> hasGl = Vector.GreaterThan(gl, new Vector<float>(0.0001f));
			Vector<float> safeGl = Vector.ConditionalSelect(hasGl, gl, one);
			fgx = Vector.ConditionalSelect(hasGl, fgx / safeGl, zero);
			fgy = Vector.ConditionalSelect(hasGl, fgy / safeGl, -one);
			return (fd, fgx, fgy);
		}

		float cx = (c.Left + c.Right) * 0.5f;
		float cy = (c.Top + c.Bottom) * 0.5f;
		Vector<float> dx = x - new Vector<float>(cx);
		Vector<float> dy = y - new Vector<float>(cy);
		Vector<float> qx = Vector.Abs(dx) - new Vector<float>((c.Right - c.Left) * 0.5f) + new Vector<float>(c.Radius);
		Vector<float> qy = Vector.Abs(dy) - new Vector<float>((c.Bottom - c.Top) * 0.5f) + new Vector<float>(c.Radius);
		Vector<float> ox = Vector.Max(qx, zero), oy = Vector.Max(qy, zero);
		Vector<float> len = Vector.SquareRoot(ox * ox + oy * oy);
		Vector<float> d = len + Vector.Min(Vector.Max(qx, qy), zero) - new Vector<float>(c.Radius);
		Vector<float> sx = Vector.ConditionalSelect(Vector.GreaterThanOrEqual(dx, zero), one, -one);
		Vector<float> sy = Vector.ConditionalSelect(Vector.GreaterThanOrEqual(dy, zero), one, -one);
		Vector<int> corner = Vector.GreaterThan(Vector.Min(qx, qy), zero);
		Vector<float> safeLen = Vector.Max(len, new Vector<float>(0.0001f));
		Vector<float> cornerX = sx * ox / safeLen, cornerY = sy * oy / safeLen;
		Vector<int> xSide = Vector.GreaterThanOrEqual(qx, qy);
		Vector<float> straightX = Vector.ConditionalSelect(xSide, sx, zero);
		Vector<float> straightY = Vector.ConditionalSelect(xSide, zero, sy);
		Vector<float> gx = Vector.ConditionalSelect(corner, cornerX, straightX);
		Vector<float> gy = Vector.ConditionalSelect(corner, cornerY, straightY);
		return (d, gx, gy);
	}

	private static Vector<float> Sdf(ShadeContext c, Vector<float> x, Vector<float> y)
	{
		Vector<float> zero = Vector<float>.Zero;
		float cx = (c.Left + c.Right) * 0.5f;
		float cy = (c.Top + c.Bottom) * 0.5f;
		Vector<float> qx = Vector.Abs(x - new Vector<float>(cx)) - new Vector<float>((c.Right - c.Left) * 0.5f) + new Vector<float>(c.Radius);
		Vector<float> qy = Vector.Abs(y - new Vector<float>(cy)) - new Vector<float>((c.Bottom - c.Top) * 0.5f) + new Vector<float>(c.Radius);
		Vector<float> mx = Vector.Max(qx, zero), my = Vector.Max(qy, zero);
		Vector<float> a = Vector.SquareRoot(mx * mx + my * my) + Vector.Min(Vector.Max(qx, qy), zero) - new Vector<float>(c.Radius);
		int side = (int)c.Side;
		Vector<float> b = side < 1 ? y - new Vector<float>(c.Edge) :
			(side < 2 ? x - new Vector<float>(c.Edge) :
			(side < 3 ? new Vector<float>(c.Edge) - x : new Vector<float>(c.Edge) - y));
		Vector<float> ux = Vector.Max(new Vector<float>(c.Flare) - a, zero);
		Vector<float> uy = Vector.Max(new Vector<float>(c.Flare) - b, zero);
		return Vector.Max(new Vector<float>(c.Flare), Vector.Min(a, b)) - Vector.SquareRoot(ux * ux + uy * uy);
	}

	private static (Vector<float> R, Vector<float> G, Vector<float> B) Room(Vector<float> x, Vector<float> y, float light)
	{
		Vector<float> yy = y + new Vector<float>(0.22f) * x;
		Vector<float> lampA = Smooth(0.26f, 0.40f, yy) * (Vector<float>.One - Smooth(0.52f, 0.86f, yy));
		Vector<float> lampB = Smooth(-0.66f, -0.52f, yy) * (Vector<float>.One - Smooth(-0.46f, -0.20f, yy));
		Vector<float> up = Smooth(-0.4f, 1f, yy);
		Vector<float> kr = new Vector<float>(0.018f) + new Vector<float>(0.085f) * up +
			new Vector<float>(0.94f) * lampA + new Vector<float>(0.34f) * lampB;
		Vector<float> kg = new Vector<float>(0.020f) + new Vector<float>(0.092f) * up +
			new Vector<float>(0.965f) * lampA + new Vector<float>(0.38f) * lampB;
		Vector<float> kb = new Vector<float>(0.025f) + new Vector<float>(0.105f) * up +
			lampA + new Vector<float>(0.45f) * lampB;
		Vector<float> skyT = Smooth(0.02f, 0.40f, yy);
		Vector<float> sr = new Vector<float>(0.52f) + new Vector<float>(0.47f) * skyT;
		Vector<float> sg = new Vector<float>(0.55f) + new Vector<float>(0.445f) * skyT;
		Vector<float> sb = new Vector<float>(0.61f) + new Vector<float>(0.39f) * skyT;
		Vector<float> skyU = Smooth(0.50f, 0.99f, yy);
		sr += (new Vector<float>(0.66f) - sr) * skyU;
		sg += (new Vector<float>(0.69f) - sg) * skyU;
		sb += (new Vector<float>(0.75f) - sb) * skyU;
		Vector<float> groundT = Smooth(0.02f, -0.50f, yy);
		Vector<float> gr = new Vector<float>(0.13f) + new Vector<float>(0.73f) * groundT;
		Vector<float> gg = new Vector<float>(0.14f) + new Vector<float>(0.74f) * groundT;
		Vector<float> gb = new Vector<float>(0.17f) + new Vector<float>(0.74f) * groundT;
		Vector<float> groundU = Smooth(-0.55f, -0.98f, yy);
		gr += (new Vector<float>(0.50f) - gr) * groundU;
		gg += (new Vector<float>(0.53f) - gg) * groundU;
		gb += (new Vector<float>(0.58f) - gb) * groundU;
		Vector<float> horiz = Smooth(-0.015f, 0.045f, yy);
		Vector<float> l = new(light);
		return (
			kr + (gr + (sr - gr) * horiz - kr) * l,
			kg + (gg + (sg - gg) * horiz - kg) * l,
			kb + (gb + (sb - gb) * horiz - kb) * l);
	}

	private static Vector<float> Smooth(float e0, float e1, Vector<float> x)
	{
		Vector<float> zero = Vector<float>.Zero, one = Vector<float>.One;
		Vector<float> t = Clamp((x - new Vector<float>(e0)) / new Vector<float>(e1 - e0), zero, one);
		return t * t * (new Vector<float>(3f) - new Vector<float>(2f) * t);
	}

	private static Vector<float> Clamp(Vector<float> v, Vector<float> lo, Vector<float> hi) =>
		Vector.Min(Vector.Max(v, lo), hi);

	private static void ShadeScalar(ShadeContext c, float x, float y, float h, float sx, float sy,
		out float r, out float g, out float b)
	{
		float d, gx, gy;
		if (c.Flare > 0f)
		{
			d = SdfScalar(c, x, y);
			gx = (SdfScalar(c, x + 1f, y) - SdfScalar(c, x - 1f, y)) * 0.5f;
			gy = (SdfScalar(c, x, y + 1f) - SdfScalar(c, x, y - 1f)) * 0.5f;
			float gl = MathF.Sqrt(gx * gx + gy * gy);
			if (gl > 0.0001f) { gx /= gl; gy /= gl; } else { gx = 0f; gy = -1f; }
		}
		else
		{
			SdfGradientScalar(c, x, y, out d, out gx, out gy);
		}
		float inside = MathF.Max(-d, 0f);
		float u = 1f - Math.Clamp(inside / c.Rim, 0f, 1f);
		float line = 0f, shade = 0f;
		if (c.Part != ChromaPart.Flow)
		{
			float lit = 0.5f - 0.5f * (gx * 0.4472136f + gy * 0.8944272f);
			line = SmoothScalar(0.55f, 0.80f, u) * (1f - SmoothScalar(0.86f, 1f, u)) *
				(0.16f + 0.55f * lit + (0.09f + 0.10f * lit) * c.Light);
			shade = SmoothScalar(0.80f, 1f, u) *
				(0.25f + (0.38f * (1f - lit) - 0.25f) * c.Light);
		}
		float nx = -sx * 0.62f * (1f - 0.6f * u) + gx * 1.9f * u * u;
		float ny = -sy * 0.62f * (1f - 0.6f * u) + gy * 1.9f * u * u;
		float inv = 1f / MathF.Sqrt(nx * nx + ny * ny + 1f);
		nx *= inv; ny *= inv;
		float nz = inv;
		RoomScalar(2f * nz * nx, -2f * nz * ny, c.Light, out float rr, out float rg, out float rb);
		float glow = rr * 0.2126f + rg * 0.7152f + rb * 0.0722f;
		float face = SmoothScalar(1f, 0.35f, u);
		float invK = 1f / (1f + glow * c.Hold);
		float invS = 1f / (1f + (1f - glow) * c.Hold);
		float kkr = rr * invK, kkg = rg * invK, kkb = rb * invK;
		float ssr = 1f - (1f - rr) * invS, ssg = 1f - (1f - rg) * invS, ssb = 1f - (1f - rb) * invS;
		float cr = rr + ((kkr + (ssr - kkr) * c.Light) - rr) * face;
		float cg = rg + ((kkg + (ssg - kkg) * c.Light) - rg) * face;
		float cb = rb + ((kkb + (ssb - kkb) * c.Light) - rb) * face;
		float calm = 1f / (1f + face * MathF.Max(c.Hold - 2.6f, 0f));
		float swell = 1f + 0.10f * h * (1f + (0.8f * calm - 1f) * c.Light);
		cr *= swell; cg *= swell; cb *= swell;
		cr += (1f - cr) * line; cg += (1f - cg) * line; cb += (1f - cb) * line;
		cr *= 1f - shade; cg *= 1f - shade; cb *= 1f - shade;
		float nh = MathF.Max(nx * -0.2720533f + ny * -0.4016024f + nz * 0.8744495f, 0f);
		float spec = (Pow220(nh) * 0.9f + Pow24(nh) * 0.06f) * (1f - 0.55f * face) * calm;
		r = Math.Clamp(cr + spec, 0f, 1f);
		g = Math.Clamp(cg + spec, 0f, 1f);
		b = Math.Clamp(cb + spec, 0f, 1f);
	}

	private static void ShadeEdgeScalar(ShadeContext c, float x, float y,
		out float r, out float g, out float b, out float a)
	{
		float d, gx, gy;
		if (c.Flare > 0f)
		{
			d = SdfScalar(c, x, y);
			gx = (SdfScalar(c, x + 1f, y) - SdfScalar(c, x - 1f, y)) * 0.5f;
			gy = (SdfScalar(c, x, y + 1f) - SdfScalar(c, x, y - 1f)) * 0.5f;
			float gl = MathF.Sqrt(gx * gx + gy * gy);
			if (gl > 0.0001f) { gx /= gl; gy /= gl; } else { gx = 0f; gy = -1f; }
		}
		else
		{
			SdfGradientScalar(c, x, y, out d, out gx, out gy);
		}
		float u = 1f - Math.Clamp(MathF.Max(-d, 0f) / c.Rim, 0f, 1f);
		float lit = 0.5f - 0.5f * (gx * 0.4472136f + gy * 0.8944272f);
		float line = SmoothScalar(0.55f, 0.80f, u) * (1f - SmoothScalar(0.86f, 1f, u)) *
			(0.16f + 0.55f * lit + (0.09f + 0.10f * lit) * c.Light);
		float shade = SmoothScalar(0.80f, 1f, u) *
			(0.25f + (0.38f * (1f - lit) - 0.25f) * c.Light);
		r = g = b = line * (1f - shade);
		a = 1f - (1f - line) * (1f - shade);
	}

	private static void SdfGradientScalar(ShadeContext c, float x, float y, out float d, out float gx, out float gy)
	{
		float cx = (c.Left + c.Right) * 0.5f;
		float cy = (c.Top + c.Bottom) * 0.5f;
		float dx = x - cx, dy = y - cy;
		float qx = MathF.Abs(dx) - (c.Right - c.Left) * 0.5f + c.Radius;
		float qy = MathF.Abs(dy) - (c.Bottom - c.Top) * 0.5f + c.Radius;
		float ox = MathF.Max(qx, 0f), oy = MathF.Max(qy, 0f);
		float len = MathF.Sqrt(ox * ox + oy * oy);
		d = len + MathF.Min(MathF.Max(qx, qy), 0f) - c.Radius;
		float sx = dx >= 0f ? 1f : -1f;
		float sy = dy >= 0f ? 1f : -1f;
		if (qx > 0f && qy > 0f)
		{
			float safe = MathF.Max(len, 0.0001f);
			gx = sx * ox / safe;
			gy = sy * oy / safe;
		}
		else if (qx >= qy)
		{
			gx = sx;
			gy = 0f;
		}
		else
		{
			gx = 0f;
			gy = sy;
		}
	}

	private static float SdfScalar(ShadeContext c, float x, float y)
	{
		float cx = (c.Left + c.Right) * 0.5f;
		float cy = (c.Top + c.Bottom) * 0.5f;
		float qx = MathF.Abs(x - cx) - (c.Right - c.Left) * 0.5f + c.Radius;
		float qy = MathF.Abs(y - cy) - (c.Bottom - c.Top) * 0.5f + c.Radius;
		float mx = MathF.Max(qx, 0f), my = MathF.Max(qy, 0f);
		float a = MathF.Sqrt(mx * mx + my * my) + MathF.Min(MathF.Max(qx, qy), 0f) - c.Radius;
		int side = (int)c.Side;
		float b = side < 1 ? y - c.Edge :
			(side < 2 ? x - c.Edge :
			(side < 3 ? c.Edge - x : c.Edge - y));
		float ux = MathF.Max(c.Flare - a, 0f), uy = MathF.Max(c.Flare - b, 0f);
		return MathF.Max(c.Flare, MathF.Min(a, b)) - MathF.Sqrt(ux * ux + uy * uy);
	}

	private static void RoomScalar(float x, float y, float light, out float r, out float g, out float b)
	{
		float yy = y + 0.22f * x;
		float lampA = SmoothScalar(0.26f, 0.40f, yy) * (1f - SmoothScalar(0.52f, 0.86f, yy));
		float lampB = SmoothScalar(-0.66f, -0.52f, yy) * (1f - SmoothScalar(-0.46f, -0.20f, yy));
		float up = SmoothScalar(-0.4f, 1f, yy);
		float kr = 0.018f + 0.085f * up + 0.94f * lampA + 0.34f * lampB;
		float kg = 0.020f + 0.092f * up + 0.965f * lampA + 0.38f * lampB;
		float kb = 0.025f + 0.105f * up + lampA + 0.45f * lampB;
		float skyT = SmoothScalar(0.02f, 0.40f, yy);
		float sr = 0.52f + 0.47f * skyT, sg = 0.55f + 0.445f * skyT, sb = 0.61f + 0.39f * skyT;
		float skyU = SmoothScalar(0.50f, 0.99f, yy);
		sr += (0.66f - sr) * skyU; sg += (0.69f - sg) * skyU; sb += (0.75f - sb) * skyU;
		float groundT = SmoothScalar(0.02f, -0.50f, yy);
		float gr = 0.13f + 0.73f * groundT, gg = 0.14f + 0.74f * groundT, gb = 0.17f + 0.74f * groundT;
		float groundU = SmoothScalar(-0.55f, -0.98f, yy);
		gr += (0.50f - gr) * groundU; gg += (0.53f - gg) * groundU; gb += (0.58f - gb) * groundU;
		float horiz = SmoothScalar(-0.015f, 0.045f, yy);
		r = kr + (gr + (sr - gr) * horiz - kr) * light;
		g = kg + (gg + (sg - gg) * horiz - kg) * light;
		b = kb + (gb + (sb - gb) * horiz - kb) * light;
	}

	private static float SmoothScalar(float e0, float e1, float x)
	{
		float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
		return t * t * (3f - 2f * t);
	}

	private static float Pow24(float x)
	{
		float x2 = x * x, x4 = x2 * x2, x8 = x4 * x4, x16 = x8 * x8;
		return x16 * x8;
	}

	private static float Pow220(float x)
	{
		float x2 = x * x, x4 = x2 * x2, x8 = x4 * x4, x16 = x8 * x8;
		float x32 = x16 * x16, x64 = x32 * x32, x128 = x64 * x64;
		return x128 * x64 * x16 * x8 * x4;
	}

	private static void LiquidSlopeShared(float qx, float qy, float t, out float h, out float sx, out float sy)
	{
		float a1 = 0.8f * qy + 0.31f * t + 1.7f;
		(float sa1, float ca1) = MathF.SinCos(a1);
		float b1 = 0.7f * qx - 0.27f * t + 0.4f;
		(float sb1, float cb1) = MathF.SinCos(b1);
		float x1 = qx + 0.9f * sa1;
		float y1 = qy + 0.9f * cb1;
		float x1x = qx + LiquidStep + 0.9f * sa1;
		float y1x = qy + 0.9f * ShiftCos(cb1, sb1, 0.7f * LiquidStep);
		float x1y = qx + 0.9f * ShiftSin(sa1, ca1, 0.8f * LiquidStep);
		float y1y = qy + LiquidStep + 0.9f * cb1;

		float a2 = 1.7f * y1 - 0.38f * t + 4.1f;
		(float sa2, float ca2) = MathF.SinCos(a2);
		float b2 = 1.5f * x1 + 0.33f * t + 2.2f;
		(float sb2, float cb2) = MathF.SinCos(b2);
		float x2 = x1 + 0.55f * sa2;
		float y2 = y1 + 0.55f * cb2;
		float x2x = x1x + 0.55f * ShiftSin(sa2, ca2, 1.7f * (y1x - y1));
		float y2x = y1x + 0.55f * ShiftCos(cb2, sb2, 1.5f * (x1x - x1));
		float x2y = x1y + 0.55f * ShiftSin(sa2, ca2, 1.7f * (y1y - y1));
		float y2y = y1y + 0.55f * ShiftCos(cb2, sb2, 1.5f * (x1y - x1));

		float a3 = 2.9f * y2 + 0.46f * t + 0.9f;
		(float sa3, float ca3) = MathF.SinCos(a3);
		float b3 = 2.6f * x2 - 0.41f * t + 5.3f;
		(float sb3, float cb3) = MathF.SinCos(b3);
		float x3 = x2 + 0.3f * sa3;
		float y3 = y2 + 0.3f * cb3;
		float x3x = x2x + 0.3f * ShiftSin(sa3, ca3, 2.9f * (y2x - y2));
		float y3x = y2x + 0.3f * ShiftCos(cb3, sb3, 2.6f * (x2x - x2));
		float x3y = x2y + 0.3f * ShiftSin(sa3, ca3, 2.9f * (y2y - y2));
		float y3y = y2y + 0.3f * ShiftCos(cb3, sb3, 2.6f * (x2y - x2));

		float c = 1.15f * x3 + 0.6f;
		float d = 0.95f * y3 - 0.2f;
		float e = 1.9f * y3 + 1.3f * x3;
		(float sc, float cc) = MathF.SinCos(c);
		(float sd, float cd) = MathF.SinCos(d);
		(float se, float ce) = MathF.SinCos(e);
		h = 0.6f * sc * cd + 0.28f * se;

		float dcx = 1.15f * (x3x - x3), ddx = 0.95f * (y3x - y3);
		float dex = 1.9f * (y3x - y3) + 1.3f * (x3x - x3);
		float hx = 0.6f * ShiftSin(sc, cc, dcx) * ShiftCos(cd, sd, ddx) + 0.28f * ShiftSin(se, ce, dex);
		float dcy = 1.15f * (x3y - x3), ddy = 0.95f * (y3y - y3);
		float dey = 1.9f * (y3y - y3) + 1.3f * (x3y - x3);
		float hy = 0.6f * ShiftSin(sc, cc, dcy) * ShiftCos(cd, sd, ddy) + 0.28f * ShiftSin(se, ce, dey);
		sx = (hx - h) / LiquidStep;
		sy = (hy - h) / LiquidStep;
	}

	private static float ShiftSin(float s, float c, float d)
	{
		float d2 = d * d;
		float cd = 1f + d2 * (-0.5f + d2 * (1f / 24f - d2 / 720f));
		float sd = d * (1f + d2 * (-1f / 6f + d2 * (1f / 120f - d2 / 5040f)));
		return s * cd + c * sd;
	}

	private static float ShiftCos(float c, float s, float d)
	{
		float d2 = d * d;
		float cd = 1f + d2 * (-0.5f + d2 * (1f / 24f - d2 / 720f));
		float sd = d * (1f + d2 * (-1f / 6f + d2 * (1f / 120f - d2 / 5040f)));
		return c * cd - s * sd;
	}
}
