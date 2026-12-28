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
	internal bool RetryPending => _session is { RetryAt: < long.MaxValue };
	internal event Action? StatusChanged;
	private void OnStatusChanged() => StatusChanged?.Invoke();

	internal float? ReadIfDue()
	{
		if (_shutdown.IsCancellationRequested || Volatile.Read(ref _changing) != 0) return null;
		var session = _session;
		if (session == null) return null;
		// Only a visible temperature read drives recovery. No timer or background elevation.
		if (session.RetryAt <= TickCount())
		{
			_ = ChangeAsync("automatic", "automatic", interactive: false, retry: session);
			return null;
		}
		return session.ReadIfDue();
	}

	internal Func<bool> DriverInstalled { get; init; } = DetectDriver;
	internal Func<string, Process> StartElevated { get; init; } = Elevate;
	internal Action RunInstalledTask { get; init; } = StartTask;
	internal string? SessionPipeName { get; init; }
	internal Func<long> TickCount { get; init; } = static () => Environment.TickCount64;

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
	internal Task<(bool Applied, CpuTemperatureStatus Status)> ChangeAsync(string previous, string mode, bool interactive = true) =>
		ChangeAsync(previous, mode, interactive, retry: null);

	private Task<(bool Applied, CpuTemperatureStatus Status)> ChangeAsync(string previous, string mode, bool interactive, Session? retry)
	{
		if (mode is not ("off" or "prompt" or "automatic")) return Task.FromResult((false, Failed));
		if (Interlocked.Exchange(ref _changing, 1) != 0) return Task.FromResult((false, Starting));
		return Task.Run(async () =>
		{
			bool applied = false;
			bool taskStarted = false;
			try
			{
				_shutdown.Token.ThrowIfCancellationRequested();
				if (!interactive) OnStatusChanged();
				if (retry != null)
				{
					if (!ReferenceEquals(_session, retry)) return (false, _status);
					Disconnect();
				}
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
				var session = new Session(this, mode == "automatic", retry?.NextAttempt ?? 0);
				_session = session;
				using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
				timeout.CancelAfter(TimeSpan.FromSeconds(15));
				timeout.Token.ThrowIfCancellationRequested();
				if (mode == "automatic")
				{
					RunInstalledTask();
					taskStarted = true;
				}
				await session.ConnectAsync(helper, timeout.Token);
				_status = session.Status;
				return (true, session.Status);
			}
			catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
			{
				return (false, _status = Off);
			}
			catch (Win32Exception error) when (error.NativeErrorCode == 1223)
			{
				return (false, _status = Canceled);
			}
			catch (Exception error)
			{
				PlatformLog.Log($"CPU temperature ({mode}): {error.Message}");
				if (taskStarted && error is IOException or OperationCanceledException)
				{
					_session?.ConnectionLost();
					return (applied, _status = Failed);
				}
				if (_session?.Status == Starting) Disconnect();
				return (applied, _status = error is UnauthorizedAccessException ? NeedsAdmin : mode == "automatic" ? NeedsSetup : Failed);
			}
			finally
			{
				if (_shutdown.IsCancellationRequested) Disconnect();
				Volatile.Write(ref _changing, 0);
				if (!interactive) OnStatusChanged();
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

	private sealed class Session(CpuTemperatureMonitor owner, bool automatic, int attempt) : IDisposable
	{
		private static ReadOnlySpan<int> RetryDelaysMs => [0, 2_000, 10_000, 60_000];
		private readonly NamedPipeServerStream _pipe = new(owner.SessionPipeName ?? PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
			PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
		private readonly byte[] _reply = new byte[ReplySize];
		private sealed record Reading(CpuTemperatureStatus Status, float? Value, long SampledAt, long RetryAt = long.MaxValue);
		private volatile Reading _last = new(Starting, null, 0);
		private Task _pending = Task.CompletedTask;

		internal CpuTemperatureStatus Status => _last.Status;
		internal long RetryAt => _last.RetryAt;
		internal int NextAttempt => attempt + 1;

		private void Publish(Reading reading)
		{
			var previous = _last.Status;
			_last = reading;
			if (previous != reading.Status && ReferenceEquals(owner._session, this) && Volatile.Read(ref owner._changing) == 0)
				owner.OnStatusChanged();
		}

		internal void ConnectionLost()
		{
			_pipe.Dispose();
			// A helper without a supported sensor can intentionally exit after its first reply.
			if (Status == NoSensor) return;
			long retryAt = automatic && attempt < RetryDelaysMs.Length ? owner.TickCount() + RetryDelaysMs[attempt] : long.MaxValue;
			Publish(new(Failed, null, 0, retryAt));
		}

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
			if (reading.Status is not (Ready or NoSensor)) return null;
			if (!_pipe.IsConnected)
			{
				if (reading.Status == Ready && _pending.IsCompleted) ConnectionLost();
				return null;
			}
			long age = owner.TickCount() - reading.SampledAt;
			if (_pending.IsCompleted && age >= 900)
			{
				_pending = RefreshAsync();
				if (_pending.IsCompleted) return _last.Value;
			}
			return age < 3000 ? reading.Value : null;
		}

		private async Task RefreshAsync()
		{
			try
			{
				using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
				await _pipe.WriteAsync(new byte[] { Read }, timeout.Token);
				await ReceiveAsync(timeout.Token);
				// A handshake alone doesn't prove a restarting helper can stay up.
				if (Status == Ready) attempt = 0;
			}
			catch (Exception error)
			{
				ConnectionLost();
				PlatformLog.Log("CPU temperature: " + error.Message);
			}
		}

		private async Task ReceiveAsync(CancellationToken token)
		{
			await _pipe.ReadExactlyAsync(_reply, token);
			var status = Decode(_reply, out float? value);
			Publish(new(status, value, owner.TickCount()));
		}

		public void Dispose() => _pipe.Dispose();
	}
}
