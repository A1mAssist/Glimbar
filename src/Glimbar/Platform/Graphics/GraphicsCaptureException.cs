using System;

namespace Glimbar.Platform.Graphics;

public sealed class GraphicsCaptureException : Exception
{
	public GraphicsCaptureException(string message)
		: base(message)
	{
	}

	public GraphicsCaptureException(string message, Exception innerException)
		: base(message, innerException)
	{
	}
}
