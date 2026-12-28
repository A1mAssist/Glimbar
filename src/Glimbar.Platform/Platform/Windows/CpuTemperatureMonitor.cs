using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using static Glimbar.Platform.Windows.CpuTemperatureProtocol;
using static Glimbar.Platform.Windows.CpuTemperatureStatus;

namespace Glimbar.Platform.Windows;

internal sealed class CpuTemperatureMonitor : IDisposable
{
	private readonly CancellationTokenSource _shutdown = new();
	private volatile Session? _session;
	private volatile CpuTemperatureStatus _status = Off;
	private int _changing;

	internal CpuTemperatureStatus Status => Volatile.Read(ref _changing) != 0 ? Starting : _session?.Status ?? _status;
	internal float? ReadIfDue() => _session?.ReadIfDue();

	internal Func<bool> DriverInstalled { get; init; } = DetectDriver;
	internal Func<string, Process> StartElevated { get; init; } = Elevate;
	internal Action RunInstalledTask { get; init; } = StartTask;
	internal string? SessionPipeName { get; init; }

	private static bool DetectDriver()
	{
		try
		{
			foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
			{
				using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
				using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
				if (Version.TryParse(key?.GetValue("DisplayVersion") as string, out _)) return true;
			}
		}
		catch (Exception error) { PlatformLog.Log("PawnIO detection: " + error.Message); }
		return false;
	}

	internal void Start(string mode)
	{
		if (mode is "prompt" or "automatic") _ = ChangeAsync(mode, mode, interactive: false);
	}

	internal static void RemoveOnUninstall()
	{
		try
		{
			if (!File.Exists(InstalledPath)) return;
			using var process = Elevate("--remove");
			if (process.WaitForExit(5000)) CheckExit(process);
		}
		catch (Exception error) { PlatformLog.Log("CPU helper cleanup: " + error.Message); }
	}

	// An automatic launch may run an existing task, never install or repair one without a click.
	internal Task<(bool Applied, CpuTemperatureStatus Status)> ChangeAsync(string previous, string mode, bool interactive = true)
	{
		if (mode is not ("off" or "prompt" or "automatic")) return Task.FromResult((false, Failed));
		if (Interlocked.Exchange(ref _changing, 1) != 0) return Task.FromResult((false, Starting));
		return Task.Run(async () =>
		{
			bool applied = false;
			try
			{
				if (mode != "off" && !DriverInstalled()) return (false, _status = MissingDriver);
				_shutdown.Token.ThrowIfCancellationRequested();
				bool remove = previous == "automatic" && mode != "automatic";
				if (mode == "off")
				{
					if (remove) await RunSetup("--remove");
					Disconnect();
					return (true, _status = Off);
				}
				if (mode == "automatic" && interactive && (previous != mode || _status == NeedsSetup))
				{
					if (previous == mode) Disconnect();
					await RunSetup("--install");
					applied = true; // Keep the removal option even if the first sample fails.
				}
				using Process? helper = mode == "prompt" ? StartElevated(remove ? "--remove-and-serve" : "--serve") : null;
				Disconnect();
				var session = new Session(SessionPipeName ?? PipeName);
				_session = session;
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
				timeout.CancelAfter(TimeSpan.FromSeconds(15));
				timeout.Token.ThrowIfCancellationRequested();
				if (mode == "automatic") RunInstalledTask();
				await session.ConnectAsync(helper, timeout.Token);
				_status = session.Status;
				return (true, session.Status);
			}
			catch (Win32Exception error) when (error.NativeErrorCode == 1223)
			{
				return (false, _status = Canceled);
			}
			catch (Exception error)
			{
				if (_session?.Status == Starting) Disconnect();
				PlatformLog.Log($"CPU temperature ({mode}): {error.Message}");
				return (applied, _status = error is UnauthorizedAccessException ? NeedsAdmin : mode == "automatic" ? NeedsSetup : Failed);
			}
			finally
			{
				if (_shutdown.IsCancellationRequested) Disconnect();
				Volatile.Write(ref _changing, 0);
			}
		});
	}

	private static Process Elevate(string command) => Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Executable))
	{
		UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory,
		ArgumentList = { command, Sid }
	}) ?? throw new InvalidOperationException("CPU helper did not start.");

	private async Task RunSetup(string command)
	{
		using var process = StartElevated(command);
		await process.WaitForExitAsync(_shutdown.Token);
		CheckExit(process);
	}

	private static void CheckExit(Process process)
	{
		if (process.ExitCode == 5) throw new UnauthorizedAccessException("Use the same administrator account.");
		if (process.ExitCode != 0) throw new InvalidOperationException($"CPU helper exited: 0x{process.ExitCode:X8}");
	}

	private static void StartTask()
	{
		dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
		service.Connect();
		dynamic task = service.GetFolder(@"\").GetTask(TaskName);
		dynamic actions = task.Definition.Actions;
		if (actions.Count != 1 || !string.Equals((string)actions[1].Path, InstalledPath, StringComparison.OrdinalIgnoreCase)
			|| actions[1].Arguments != "--serve " + Sid || !File.Exists(InstalledPath))
			throw new InvalidOperationException("The CPU helper task needs repair.");
		task.Run(null);
	}

	private void Disconnect() => Interlocked.Exchange(ref _session, null)?.Dispose();

	public void Dispose()
	{
		_shutdown.Cancel();
		Disconnect();
	}

	private sealed class Session(string name) : IDisposable
	{
		private readonly NamedPipeServerStream _pipe = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
			PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
		private readonly byte[] _reply = new byte[ReplySize];
		private sealed record Reading(CpuTemperatureStatus Status, float? Value, long SampledAt);
		private volatile Reading _last = new(Starting, null, 0);
		private Task _pending = Task.CompletedTask;

		internal CpuTemperatureStatus Status => _last.Status;

		internal async Task ConnectAsync(Process? process, CancellationToken token)
		{
			Task connected = _pipe.WaitForConnectionAsync(token);
			if (process != null)
			{
				using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
				if (await Task.WhenAny(connected, process.WaitForExitAsync(wait.Token)) != connected)
				{
					token.ThrowIfCancellationRequested();
					CheckExit(process);
				}
				wait.Cancel();
			}
			await connected;
			await ReceiveAsync(token);
		}

		internal float? ReadIfDue()
		{
			var reading = _last;
			if (reading.Status is not (Ready or NoSensor) || !_pipe.IsConnected) return null;
			long age = Environment.TickCount64 - reading.SampledAt;
			if (_pending.IsCompleted && age >= 900)
				_pending = RefreshAsync();
			return age < 3000 ? reading.Value : null;
		}

		private async Task RefreshAsync()
		{
			try
			{
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
				await _pipe.WriteAsync(new byte[] { Read }, timeout.Token);
				await ReceiveAsync(timeout.Token);
			}
			catch (Exception error)
			{
				_last = new(Failed, null, 0);
				_pipe.Dispose();
				PlatformLog.Log("CPU temperature: " + error.Message);
			}
		}

		private async Task ReceiveAsync(CancellationToken token)
		{
			await _pipe.ReadExactlyAsync(_reply, token);
			var status = Decode(_reply, out float? value);
			_last = new(status, value, Environment.TickCount64);
		}

		public void Dispose() => _pipe.Dispose();
	}
}
