using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;
using Vortice.Direct2D1;
using Windows.Graphics;
using Windows.UI.Composition;
using WinRT;

namespace Glimbar.Platform.Graphics;

// CompositionPath asks for an ID2D1Geometry via IGeometrySource2DInterop (windows.graphics.interop.h).
// Use the D2D already shipped with DirectComposition instead of loading a second drawing library.
internal sealed class CompositionPathSource : IDisposable
{
	private sealed class Source : IGeometrySource2D
	{
		public ID2D1PathGeometry? Geometry;
	}

	// Each window owns its bridge. Only the vtable is shared across compositor threads.
	private readonly Source _source = new();
	private readonly IObjectReference _sourceRef;
	private readonly IObjectReference _pathFactory;
	private readonly ID2D1Factory _factory;
	private readonly Vector2[] _batch = new Vector2[64];

	static unsafe CompositionPathSource()
	{
		var table = (nint*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(CompositionPathSource), 5 * IntPtr.Size);
		*(WinRT.Interop.IUnknownVftbl*)table = WinRT.Interop.IUnknownVftbl.AbiToProjectionVftbl;
		table[3] = (nint)(delegate* unmanaged[Stdcall]<nint, nint*, int>)&GetGeometry;
		table[4] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)&TryGetGeometryUsingFactory;
		ComWrappersSupport.RegisterComInterfaceEntries(typeof(Source),
		[
			new() { IID = typeof(IGeometrySource2D).GUID, Vtable = ABI.Windows.Graphics.IGeometrySource2DMethods.AbiToProjectionVftablePtr },
			new() { IID = new Guid("0657AF73-53FD-47CF-84FF-C8492D2A80A3"), Vtable = (nint)table }
		]);
	}

	public CompositionPathSource()
	{
		_pathFactory = ActivationFactory.Get("Windows.UI.Composition.CompositionPath",
			new Guid("9C1E8C6A-0F33-4751-9437-EB3FB9D3AB07")); // ICompositionPathFactory
		try
		{
			_sourceRef = MarshalInterface<IGeometrySource2D>.CreateMarshaler(_source);
			_factory = D2D1.D2D1CreateFactory<ID2D1Factory>(FactoryType.MultiThreaded);
		}
		catch
		{
			_sourceRef?.Dispose();
			_pathFactory.Dispose();
			throw;
		}
	}

	public void Dispose()
	{
		_factory.Dispose();
		_sourceRef.Dispose();
		_pathFactory.Dispose();
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static unsafe int GetGeometry(nint self, nint* result)
	{
		*result = 0;
		try
		{
			nint geometry = ComWrappersSupport.FindObject<Source>(self).Geometry?.NativePointer ?? 0;
			if (geometry == 0) return unchecked((int)0x80000013); // RO_E_CLOSED
			Marshal.AddRef(geometry);
			*result = geometry;
			return 0;
		}
		catch (Exception error)
		{
			return error.HResult;
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static unsafe int TryGetGeometryUsingFactory(nint self, nint factory, nint* result)
	{
		// No factory-specific copy. Composition can realize the geometry from GetGeometry.
		*result = 0;
		return 0;
	}

	internal void Apply(CompositionPathGeometry target, Span<Vector2> points, ReadOnlySpan<int> contourCounts)
	{
		using var geometry = _factory.CreatePathGeometry();
		using (var sink = geometry.Open())
		{
			sink.SetFillMode(FillMode.Winding);
			int offset = 0;
			foreach (int count in contourCounts)
			{
				Span<Vector2> contour = points.Slice(offset, count);
				// Multiple contours form a union even when the notch is mirrored.
				if (contourCounts.Length > 1)
				{
					double area = 0;
					Vector2 previous = contour[^1];
					foreach (Vector2 point in contour)
					{
						area += (double)previous.X * point.Y - (double)previous.Y * point.X;
						previous = point;
					}
					if (area < 0) contour.Reverse();
				}
				sink.BeginFigure(contour[0], FigureBegin.Filled);
				// The taskbar wave can have hundreds of vertices. AddLines takes a whole array.
				int step = 1;
				for (; step + _batch.Length <= count; step += _batch.Length)
				{
					contour.Slice(step, _batch.Length).CopyTo(_batch);
					sink.AddLines(_batch);
				}
				for (; step < count; step++)
					sink.AddLine(contour[step]);
				sink.EndFigure(FigureEnd.Closed);
				offset += count;
			}
			sink.Close();
		}
		SetPath(target, geometry);
	}

	// ICompositionPathFactory.Create takes its own geometry reference synchronously. Pass each new
	// immutable path directly to ICompositionPathGeometry.put_Path, without a per-frame WinRT wrapper.
	private unsafe void SetPath(CompositionPathGeometry target, ID2D1PathGeometry geometry)
	{
		nint factory = _pathFactory.ThisPtr;
		nint receiver = ((IWinRTObject)target).NativeObject.ThisPtr;
		nint path = 0;
		try
		{
			_source.Geometry = geometry;
			var create = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)(*(nint**)factory)[6];
			Marshal.ThrowExceptionForHR(create(factory, _sourceRef.ThisPtr, &path));
			var putPath = (delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)receiver)[7];
			Marshal.ThrowExceptionForHR(putPath(receiver, path));
		}
		finally
		{
			_source.Geometry = null;
			if (path != 0) Marshal.Release(path);
			GC.KeepAlive(target);
			GC.KeepAlive(this);
		}
	}
}

// SKPath is mutable, including when its bounds and point count stay the same. Compare the
// actual commands before sampling curves, not the identity of a reusable renderer path.
internal sealed class CompositionOutline
{
	private const int MaxPoints = 4096;
	private const int MaxContours = 64;
	private const float SampleStep = 4f;
	private readonly record struct Segment(SKPathVerb Verb, Vector2 End, Vector2 Control = default,
		Vector2 Control2 = default, float Weight = 1f);

	private Segment[] _segments = [];
	private int _count;
	private Vector2 _origin;

	public bool Update(SKPath path, Vector2 origin = default)
	{
		int count = path.VerbCount;
		if (count > MaxPoints + MaxContours || path.PointCount > MaxPoints)
		{
			_count = 0;
			return true;
		}
		if (count > _segments.Length)
			_segments = new Segment[Math.Max(count, _segments.Length * 2)];
		bool changed = _origin != origin || _count != count;
		_origin = origin;
		_count = 0;
		using SKPath.RawIterator iterator = path.CreateRawIterator();
		Span<SKPoint> p = stackalloc SKPoint[4];
		SKPathVerb verb;
		while ((verb = iterator.Next(p)) != SKPathVerb.Done)
		{
			Segment segment = verb switch
			{
				SKPathVerb.Move => new(verb, Point(p[0])),
				SKPathVerb.Line => new(verb, Point(p[1])),
				SKPathVerb.Quad => new(verb, Point(p[2]), Point(p[1])),
				SKPathVerb.Conic => new(verb, Point(p[2]), Point(p[1]), Weight: iterator.ConicWeight()),
				SKPathVerb.Cubic => new(verb, Point(p[3]), Point(p[1]), Point(p[2])),
				_ => new(verb, default)
			};
			if (changed || _segments[_count] != segment)
			{
				_segments[_count] = segment;
				changed = true;
			}
			_count++;
		}
		return changed;

		static Vector2 Point(SKPoint point) => new(point.X, point.Y);
	}

	public bool TryApply(CompositionPathSource source, CompositionPathGeometry target)
	{
		Vector2[] points = ArrayPool<Vector2>.Shared.Rent(MaxPoints);
		try
		{
			Span<int> counts = stackalloc int[MaxContours];
			int contours = Flatten(points.AsSpan(0, MaxPoints), counts);
			if (contours == 0) return false;
			source.Apply(target, points, counts[..contours]);
			return true;
		}
		finally
		{
			ArrayPool<Vector2>.Shared.Return(points);
		}
	}

	internal int Flatten(Span<Vector2> points, Span<int> counts)
	{
		int total = 0, start = 0, contours = 0;
		Vector2 previous = default;
		for (int i = 0; i <= _count; i++)
		{
			Segment segment = i < _count ? _segments[i] : new Segment(SKPathVerb.Done, default);
			if (segment.Verb is SKPathVerb.Move or SKPathVerb.Close or SKPathVerb.Done)
			{
				if (total - start < 3)
					total = start;
				else if (contours == counts.Length)
					return 0;
				else
					counts[contours++] = total - start;
				start = total;
				if (segment.Verb != SKPathVerb.Move)
					continue;
			}
			Vector2 end = segment.End;
			if (segment.Verb is SKPathVerb.Quad or SKPathVerb.Conic or SKPathVerb.Cubic)
			{
				bool cubic = segment.Verb == SKPathVerb.Cubic;
				Vector2 a = previous, b = segment.Control, c = cubic ? segment.Control2 : end;
				float length = Vector2.Distance(a, b) + Vector2.Distance(b, c) + (cubic ? Vector2.Distance(c, end) : 0f);
				if (!float.IsFinite(length) || !float.IsFinite(segment.Weight))
					return 0;
				int steps = Math.Clamp((int)MathF.Ceiling(length / SampleStep), 2, 256);
				if (steps > points.Length - total)
					return 0;
				for (int step = 1; step < steps; step++)
				{
					float t = (float)step / steps, s = 1f - t;
					float w = 2f * segment.Weight * s * t;
					Vector2 point = cubic
						? s * s * s * a + 3f * s * s * t * b + 3f * s * t * t * c + t * t * t * end
						: (s * s * a + w * b + t * t * c) / (s * s + w + t * t);
					points[total++] = point - _origin;
				}
			}
			if (total == points.Length || !float.IsFinite(end.X) || !float.IsFinite(end.Y))
				return 0;
			points[total++] = end - _origin;
			previous = end;
		}
		return contours;
	}
}
