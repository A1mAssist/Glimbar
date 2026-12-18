using System;

namespace Glimbar.App.Features.Demo;

internal static class DemoEnvironment
{
	internal static readonly bool Desktop = Environment.GetEnvironmentVariable("GLIMBAR_DEMO_DESKTOP") == "1";
	internal static readonly bool Recording = Environment.GetEnvironmentVariable("GLIMBAR_DEMO_REC") == "1";
	internal static readonly string CallState;

	static DemoEnvironment()
	{
		string? call = Environment.GetEnvironmentVariable("GLIMBAR_DEMO_CALL");
		CallState = call is "live" or "muted" ? call : "";
	}
}
