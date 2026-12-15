using System;
using System.Collections.Generic;
using Glimbar.Rendering;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed class CardWarmUpSession(int deviceGeneration, IslandRenderer renderer, Queue<WarmUpStep> steps) : IDisposable
	{
		private bool _disposed;

		public int DeviceGeneration { get; } = deviceGeneration;
		public IslandRenderer Renderer { get; } = renderer;
		public Queue<WarmUpStep> Steps { get; } = steps;

		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;
			Renderer.Dispose();
		}
	}
}
