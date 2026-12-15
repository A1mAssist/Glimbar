using System;
using System.IO;
using System.Media;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;

namespace Glimbar.Services.Integrations;

internal static class AlarmSoundPlayer
{
	public const string _modeRepeat = "repeat";

	public const string _modeOnce = "once";

	public const string _modeOff = "off";

	private static readonly TimeSpan _repeatInterval = TimeSpan.FromSeconds(15L);

	private const int _repeatCount = 5;

	private static readonly string[] _alarmSoundFiles = new string[5]
	{
		"Alarm01.wav",
		"Alarm02.wav",
		"Ring01.wav",
		"Notify.wav",
		"Windows Notify System Generic.wav"
	};

	private static readonly object _syncRoot = new object();

	private static CancellationTokenSource? _playbackCts;

	private static SoundPlayer? _player;

	public static void PlayAlarm(string mode)
	{
		StopPlayback();
		if (mode == _modeOff)
		{
			return;
		}
		int playCount = mode == _modeOnce ? 1 : _repeatCount;
		CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
		CancellationToken token = cancellationTokenSource.Token;
		lock (_syncRoot)
		{
			_playbackCts = cancellationTokenSource;
		}
		string? soundPath = FindAlarmSound();
		Task.Run(async () =>
		{
			try
			{
				for (int index = 0; index < playCount; index++)
				{
					if (token.IsCancellationRequested)
					{
						break;
					}
					PlayTone(soundPath, token);
					if (index < playCount - 1)
					{
						await Task.Delay(_repeatInterval, token);
					}
				}
			}
			catch (OperationCanceledException)
			{
				return;
			}
			catch (Exception playbackError)
			{
				AppLogger.Log("Alarm: " + playbackError.Message);
			}
		});
	}

	public static void StopPlayback()
	{
		lock (_syncRoot)
		{
			_playbackCts?.Cancel();
			_playbackCts?.Dispose();
			_playbackCts = null;
			try
			{
				_player?.Stop();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Alarm stop: " + exception.Message);
			}
			_player?.Dispose();
			_player = null;
		}
	}

	private static void PlayTone(string? soundPath, CancellationToken cancellationToken)
	{
		try
		{
			if (soundPath == null)
			{
				SystemSounds.Exclamation.Play();
				return;
			}
			SoundPlayer soundPlayer = new SoundPlayer(soundPath);
			soundPlayer.Load();
			lock (_syncRoot)
			{
				if (cancellationToken.IsCancellationRequested)
				{
					soundPlayer.Dispose();
					return;
				}
				_player?.Dispose();
				_player = soundPlayer;
				soundPlayer.Play();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Alarm tone: " + exception.Message);
			try
			{
				SystemSounds.Exclamation.Play();
			}
			catch (Exception fallbackError)
			{
				AppLogger.Log($"Alarm fallback sound unavailable (0x{fallbackError.HResult:X8}). Skipping this tone.");
			}
		}
	}

	private static string? FindAlarmSound()
	{
		try
		{
			string mediaDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
			foreach (string fileName in _alarmSoundFiles)
			{
				string soundPath = Path.Combine(mediaDirectory, fileName);
				if (File.Exists(soundPath))
				{
					return soundPath;
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Alarm tone: " + exception.Message);
		}
		return null;
	}
}
