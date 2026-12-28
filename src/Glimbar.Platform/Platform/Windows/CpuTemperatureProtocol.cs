using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Glimbar.Core.Diagnostics;

namespace Glimbar.Platform.Windows;

internal enum CpuTemperatureStatus : byte
{
	Ready, MissingDriver, NeedsAdmin, NoSensor, Failed, Off, Starting, Canceled, NeedsSetup
}

// Shared by the desktop app and the single-file helper. No paths or driver commands cross the pipe.
internal static class CpuTemperatureProtocol
{
	internal const string Executable = "Glimbar.CpuTemperatureHelper.exe";
	internal const byte Read = 1;
	internal const int ReplySize = 1 + sizeof(float);
	internal static readonly string Sid = CurrentSid();
	private static string CurrentSid()
	{
		using var identity = WindowsIdentity.GetCurrent();
		return identity.User!.Value;
	}
	internal static string TaskName => "Glimbar.CpuTemperature." + Sid;
	internal static string InstalledPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), TaskName, Executable);
	internal static string PipeName
	{
		get
		{
			using var process = Process.GetCurrentProcess();
			return TaskName + ".v1." + process.SessionId;
		}
	}

	internal static CpuTemperatureStatus Decode(ReadOnlySpan<byte> reply, out float? celsius)
	{
		celsius = null;
		if (reply.Length != ReplySize) return CpuTemperatureStatus.Failed;
		var status = (CpuTemperatureStatus)reply[0];
		if (status is CpuTemperatureStatus.MissingDriver or CpuTemperatureStatus.NeedsAdmin or CpuTemperatureStatus.NoSensor)
			return status;
		float value = BitConverter.ToSingle(reply[1..]);
		if (status != CpuTemperatureStatus.Ready || !CpuTemperatureSelection.IsValid(value)) return CpuTemperatureStatus.Failed;
		celsius = value;
		return status;
	}
}
