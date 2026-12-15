using System;
using System.ComponentModel;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;
using SharpGen.Runtime;

namespace Glimbar.Platform.Graphics;

// One queue, one monotonically increasing series of successfully submitted signals.
// Only the device thread submits Skia work, waits or polls deferred releases.
internal sealed class D3D12FenceTimeline(D3D12FenceTimeline.Operations operations) : IDisposable
{
	internal sealed record Operations(Action Submit, Func<ulong, Result> Signal, Func<ulong> CompletedValue,
		Func<ulong, WaitHandle, Result> RegisterWait, Func<bool> DeviceRemoved, Action RetireCompletedWork);

	internal const uint DefaultTimeoutMs = 1000;
	private const uint PollIntervalMs = 250;
	private readonly AutoResetEvent _event = new(false);
	private ulong _lastSignal;

	internal Operations Api { get; set; } = operations;

	public ulong Signal()
	{
		ulong next = _lastSignal + 1;
		Api.Signal(next).CheckError();
		return _lastSignal = next;
	}

	public ulong SubmitAndSignal()
	{
		// A failed draw can leave work in the shared context, ahead of the next marker.
		Api.Submit();
		return Signal();
	}

	public bool IsComplete(ulong target)
	{
		if (target == 0) return true;
		ulong completed = Api.CompletedValue();
		if (completed == ulong.MaxValue)
			throw new InvalidOperationException("The graphics device was removed while waiting for the GPU.");
		return completed >= target;
	}

	public bool Wait(ulong target, uint timeoutMs)
	{
		if (IsComplete(target)) return true;
		if (timeoutMs == 0) return false;
		long deadline = Environment.TickCount64 + (timeoutMs == uint.MaxValue ? DefaultTimeoutMs : timeoutMs);
		Api.RegisterWait(target, _event).CheckError();
		while (!IsComplete(target))
		{
			long remaining = deadline - Environment.TickCount64;
			if (remaining <= 0) return false;
			uint result = Win32NativeApi.WaitForSingleObject(_event.SafeWaitHandle.DangerousGetHandle(),
				(uint)Math.Min(PollIntervalMs, remaining));
			if (result == uint.MaxValue) throw new Win32Exception();
		}
		return true;
	}

	public bool TryWaitForIdle(uint timeoutMs, out ulong target)
	{
		target = 0;
		try
		{
			if (Api.DeviceRemoved()) return true;
			target = SubmitAndSignal();
			if (!Wait(target, timeoutMs)) return false;
			Api.RetireCompletedWork();
			return true;
		}
		catch (Exception error)
		{
			AppLogger.Log("Graphics: unable to confirm completion during teardown: " + error.Message);
			return false;
		}
	}

	// A failed signal leaves no valid target. Retry it on the next owner-thread poll.
	public bool CanRelease(ref ulong target)
	{
		try
		{
			if (Api.DeviceRemoved()) return true;
			if (target == 0) target = SubmitAndSignal();
			if (!IsComplete(target)) return false;
			Api.RetireCompletedWork();
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	public void Dispose() => _event.Dispose();
}
