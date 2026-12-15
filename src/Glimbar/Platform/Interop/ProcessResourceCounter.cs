using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Interop;

internal static class ProcessResourceCounter
{
	private const uint GdiObjects = 0u;

	private const uint UserObjects = 1u;

	public static string DescribeCurrentProcessResources()
	{
		using Process process = Process.GetCurrentProcess();
		TimeSpan timeSpan = DateTime.Now - process.StartTime;
		return $"up {timeSpan.TotalHours:0.0} h, {GetGuiResources(process.Handle, UserObjects)} USER, {GetGuiResources(process.Handle, GdiObjects)} GDI, {process.HandleCount} handles, {process.Threads.Count} threads, {process.PrivateMemorySize64 / 1048576} MB private";
	}

	[DllImport("user32.dll", EntryPoint = "GetGuiResources")]
	private static extern uint GetGuiResources(nint process, uint flags);
}
