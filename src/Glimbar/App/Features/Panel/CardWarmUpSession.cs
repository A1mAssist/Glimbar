using System;
using System.Collections.Generic;
using Glimbar.Rendering;

namespace Glimbar.App.Features.Panel;

internal sealed class CardWarmUpSession(int deviceGeneration, IslandRenderer renderer, Queue<WarmUpStep> steps) : IDisposable
{
	private bool _disposed;

	internal int DeviceGeneration { get; } = deviceGeneration;
	internal IslandRenderer Renderer { get; } = renderer;
	internal Queue<WarmUpStep> Steps { get; } = steps;

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		Renderer.Dispose();
	}
}
