using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Windows;

internal sealed class SoundDispatcher
{
	private const double SlowCallSeconds = 0.5;

	public static SoundDispatcher Instance { get; } = new SoundDispatcher();

	private readonly BlockingCollection<(string What, Action Work)> _queue = new BlockingCollection<(string, Action)>();

	private readonly Thread _thread;

	private SoundDispatcher()
	{
		_thread = new Thread(ProcessQueue)
		{
			IsBackground = true,
			Name = "Glimbar sound"
		};
		_thread.SetApartmentState(ApartmentState.MTA);
		_thread.Start();
	}

	public bool IsSoundThread()
	{
		return Thread.CurrentThread == _thread;
	}

	public void Enqueue(string description, Action work)
	{
		try
		{
			_queue.Add((description, work));
		}
		catch (InvalidOperationException) when (_queue.IsAddingCompleted)
		{
			return;
		}
	}

	public void Shutdown(int timeoutMs)
	{
		try
		{
			_queue.CompleteAdding();
		}
		catch (ObjectDisposedException)
		{
			return;
		}
		if (!_thread.Join(timeoutMs))
		{
			AppLogger.Log("Sound: a call into Windows' sound system was still going at exit; left to end with the app");
		}
	}

	private void ProcessQueue()
	{
		foreach (var (description, work) in _queue.GetConsumingEnumerable())
		{
			long timestamp = Stopwatch.GetTimestamp();
			try
			{
				work();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Sound: " + description + " failed: " + exception.Message);
			}
			double totalSeconds = Stopwatch.GetElapsedTime(timestamp).TotalSeconds;
			if (totalSeconds >= SlowCallSeconds)
			{
				AppLogger.Log($"Sound: {description} took {totalSeconds * 1000.0:0} ms in Windows (on the sound thread; the island went on)");
			}
		}
	}
}
