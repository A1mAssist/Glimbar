using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Platform.Graphics;

internal static class ConsoleInputInjector
{
	[StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
	internal struct ConsoleInputRecord
	{
		[FieldOffset(0)]
		public ushort EventType;

		[FieldOffset(4)]
		public ConsoleKeyEvent KeyEvent;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	public struct ConsoleKeyEvent
	{
		public int KeyDown;

		public ushort RepeatCount;

		public ushort VirtualKeyCode;

		public ushort VirtualScanCode;

		public char UnicodeChar;

		public uint ControlKeyState;
	}

	public const string ConsoleInputArgument = "--console-input";

	private static readonly SemaphoreSlim _injectionGate = new SemaphoreSlim(1, 1);

	private static readonly TimeSpan _attachTimeout = TimeSpan.FromSeconds(5L);

	private const uint GenericReadWrite = 3221225472u;

	private const uint FileShareReadWrite = 3u;

	private const uint OpenExisting = 3u;

	private const uint EnableLineInput = 2u;

	private const ushort KeyEventType = 1;

	private const ushort EnterKey = 13;

	private const ushort EscapeKey = 27;

	public static async Task<bool> CheckConsoleInputAsync(int processId)
	{
		await _injectionGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			return await InjectViaHelperProcess(processId, "check", "").ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			_injectionGate.Release();
		}
	}

	public static async Task<bool> SendKeyStepsAsync(int processId, IReadOnlyList<KeyStep> keySteps, Func<bool> canContinue)
	{
		if (keySteps.Count == 0)
		{
			return false;
		}
		await _injectionGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			foreach (KeyStep step in keySteps)
			{
				if (step.Kind == KeyStepKind.Pause)
				{
					await Task.Delay(step.Milliseconds).ConfigureAwait(continueOnCapturedContext: false);
					continue;
				}
				if (!canContinue())
				{
					return false;
				}
				var (command, text) = step.Kind switch
				{
					KeyStepKind.Enter => ("enter", ""),
					KeyStepKind.Escape => ("escape", ""),
					_ => ("type", step.Text),
				};
				if (await InjectViaHelperProcess(processId, command, text).ConfigureAwait(continueOnCapturedContext: false))
				{
					continue;
				}
				return false;
			}
			return true;
		}
		finally
		{
			_injectionGate.Release();
		}
	}

	private static async Task<bool> InjectViaHelperProcess(int processId, string command, string text)
	{
		string? helperPath = Environment.ProcessPath;
		if (helperPath == null)
		{
			return false;
		}
		try
		{
			ProcessStartInfo processStartInfo = new ProcessStartInfo(helperPath)
			{
				UseShellExecute = false,
				CreateNoWindow = true
			};
			processStartInfo.ArgumentList.Add("--console-input");
			processStartInfo.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
			processStartInfo.ArgumentList.Add(command);
			processStartInfo.ArgumentList.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(text)));
			using Process? process = Process.Start(processStartInfo);
			if (process == null)
			{
				return false;
			}
			using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource(_attachTimeout);
			try
			{
				await process.WaitForExitAsync(cancellationTokenSource.Token).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				process.Kill();
				AppLogger.Log("Agent typing: the helper did not finish");
				return false;
			}
			return process.ExitCode == 0;
		}
		catch (Exception helperError) when (helperError is Win32Exception || helperError is InvalidOperationException)
		{
			AppLogger.Log("Agent typing: " + helperError.Message);
			return false;
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "AttachConsole", SetLastError = true)]
	private static extern bool AttachConsole(uint processId);

	[DllImport("kernel32.dll", EntryPoint = "FreeConsole", SetLastError = true)]
	private static extern bool FreeConsole();

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
	private static extern nint CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
	private static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GetConsoleMode", SetLastError = true)]
	private static extern bool GetConsoleMode(nint consoleHandle, out uint mode);

	[DllImport("kernel32.dll", EntryPoint = "WriteConsoleInputW", SetLastError = true)]
	private static extern bool WriteConsoleInputW(nint consoleHandle, ConsoleInputRecord[] records, uint recordCount, out uint written);

	public static int RunHelperCommand(string[] args)
	{
		if (args.Length < 4 || !int.TryParse(args[1], out var processId) || processId <= 4)
		{
			return 1;
		}
		string decodedText;
		try
		{
			decodedText = Encoding.UTF8.GetString(Convert.FromBase64String(args[3]));
		}
		catch (FormatException)
		{
			return 1;
		}
		string command = args[2];
		ConsoleInputRecord[]? records;
		if (command == "check")
		{
			records = Array.Empty<ConsoleInputRecord>();
		}
		else if (command == "enter")
		{
			records = CreateKeyRecords(13, '\r');
		}
		else if (command == "escape")
		{
			records = CreateKeyRecords(27, '\u001b');
		}
		else
		{
			records = ((!(command == "type")) ? null : decodedText.Where((char character) => !char.IsControl(character)).SelectMany((char typedChar) => CreateKeyRecords(0, typedChar)).ToArray());
		}
		if (records == null || !AttachConsole((uint)processId))
		{
			return 1;
		}
		nint consoleInput = CreateFileW("CONIN$", 3221225472u, 3u, 0, 3u, 0u, 0);
		try
		{
			if (consoleInput == -1 || consoleInput == 0)
			{
				return 1;
			}
			if (!GetConsoleMode(consoleInput, out var consoleMode) || (consoleMode & 2) != 0)
			{
				return 1;
			}
			if (records.Length == 0)
			{
				return 0;
			}
			uint writtenCount;
			return (!WriteConsoleInputW(consoleInput, records, (uint)records.Length, out writtenCount) || writtenCount != records.Length) ? 1 : 0;
		}
		finally
		{
			if (consoleInput != -1 && consoleInput != 0)
			{
				CloseHandle(consoleInput);
			}
			FreeConsole();
		}
	}

	private static ConsoleInputRecord[] CreateKeyRecords(ushort virtualKey, char character)
	{
		return new ConsoleInputRecord[2]
		{
			new ConsoleInputRecord
			{
				EventType = 1,
				KeyEvent = new ConsoleKeyEvent
				{
					KeyDown = 1,
					RepeatCount = 1,
					VirtualKeyCode = virtualKey,
					UnicodeChar = character
				}
			},
			new ConsoleInputRecord
			{
				EventType = 1,
				KeyEvent = new ConsoleKeyEvent
				{
					KeyDown = 0,
					RepeatCount = 1,
					VirtualKeyCode = virtualKey,
					UnicodeChar = character
				}
			}
		};
	}
}
