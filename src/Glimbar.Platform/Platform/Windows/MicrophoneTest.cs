using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;

namespace Glimbar.Platform.Windows;

internal sealed class MicrophoneTest : IDisposable
{
	private WasapiCapture? _capture;

	private MMDevice? _device;

	public bool IsRunning()
	{
		return _capture != null;
	}

	public bool TryStart()
	{
		if (_capture != null)
		{
			return true;
		}
		try
		{
			using MMDeviceEnumerator devices = new MMDeviceEnumerator();
			_device = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
			_capture = new WasapiCapture(_device)
			{
				ShareMode = AudioClientShareMode.Shared
			};
			_capture.DataAvailable += delegate
			{
			};
			_capture.StartRecording();
			return true;
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Mic test could not start: " + exception.Message);
			Stop();
			return false;
		}
	}

	public void Stop()
	{
		try
		{
			_capture?.StopRecording();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Mic test stop: " + exception.Message);
		}
		_capture?.Dispose();
		_capture = null;
		_device?.Dispose();
		_device = null;
	}

	public static void PlayTestSound()
	{
		Task.Run(() =>
		{
			try
			{
				string soundDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
				string? soundPath = new string[3]
				{
					"Windows Notify Calendar.wav",
					"Windows Notify System Generic.wav",
					"chimes.wav"
				}.Select((string soundFileName) => Path.Combine(soundDirectory, soundFileName)).FirstOrDefault(File.Exists);
				if (soundPath == null)
				{
					MessageBeep(0x40u);
					return;
				}
				if (!PlaySound(soundPath, 0, 0x20002u))
				{
					MessageBeep(0x40u);
				}
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Test sound: " + exception.Message);
			}
		});
	}

	[DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "PlaySoundW", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PlaySound(string soundPath, nint module, uint flags);

	[DllImport("user32.dll", EntryPoint = "MessageBeep", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool MessageBeep(uint soundType);

	public void Dispose()
	{
		Stop();
	}
}
