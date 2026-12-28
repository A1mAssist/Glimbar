using System.IO.Pipes;
using System.Security.Principal;
using Glimbar.Core.Diagnostics;
using Glimbar.Platform.Windows;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using static Glimbar.Platform.Windows.CpuTemperatureProtocol;

internal static class Program
{
	private static int Main(string[] args)
	{
		try
		{
			if (args is not [string command, string sid] || sid != Sid) return 5;
			using var identity = WindowsIdentity.GetCurrent();
			if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
			switch (command)
			{
				case "--install": BackgroundTask.Install(); break;
				case "--remove": BackgroundTask.Remove(); break;
				case "--remove-and-serve": BackgroundTask.Remove(); Serve(); break;
				case "--serve": Serve(); break;
				default: return 64;
			}
			return 0;
		}
		catch (Exception error) { return error.HResult; }
	}

	private static void Serve()
	{
		// The unprivileged app owns the pipe. It must never be able to impersonate this client.
		using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None,
			TokenImpersonationLevel.Anonymous);
		pipe.Connect(10_000);
		using var writer = new BinaryWriter(pipe);
		var computer = new Computer { IsCpuEnabled = true };
		try
		{
			if (!PawnIo.IsInstalled)
			{
				Reply(CpuTemperatureStatus.MissingDriver);
				return;
			}
			computer.Open();
			var cpu = computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
			if (cpu == null)
			{
				Reply(CpuTemperatureStatus.NoSensor);
				return;
			}
			bool amd = cpu.Identifier.ToString().StartsWith("/amdcpu/", StringComparison.OrdinalIgnoreCase);
			do
			{
				cpu.Update();
				float? temperature = CpuTemperatureSelection.Select(cpu.Sensors
					.Where(sensor => sensor.SensorType == SensorType.Temperature)
					.Select(sensor => new CpuTemperatureReading(sensor.Name, sensor.Value)), amd);
				Reply(temperature.HasValue ? CpuTemperatureStatus.Ready : CpuTemperatureStatus.NoSensor, temperature);
				// Don't keep polling when no CPU surface is visible. EOF also covers a crashed parent.
			} while (pipe.ReadByte() == Read);
		}
		catch (UnauthorizedAccessException) { Reply(CpuTemperatureStatus.NeedsAdmin); }
		catch (IOException) { /* The desktop app closed the pipe. */ }
		catch (Exception) { Reply(CpuTemperatureStatus.Failed); }
		finally { computer.Close(); }

		void Reply(CpuTemperatureStatus status, float? temperature = null)
		{
			writer.Write((byte)status);
			writer.Write(temperature ?? 0f);
			writer.Flush();
		}
	}
}
