using System;

namespace Glimbar.Platform;

public static class PlatformLog
{
	public static Action<string>? Sink { get; set; }

	public static Action? FlushSink { get; set; }

	public static Action<string>? DiagnosticSink { get; set; }

	public static void Log(string message) => Sink?.Invoke(message);

	public static void Flush() => FlushSink?.Invoke();
}
