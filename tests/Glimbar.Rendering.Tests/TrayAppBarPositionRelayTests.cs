using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glimbar.Shell.Taskbar;
using Xunit;
using static ManagedShell.Interop.NativeMethods;

namespace Glimbar.Rendering.Tests;

public sealed class TrayAppBarPositionRelayTests
{
	private static readonly Rect Requested = new() { Left = 20, Top = 30, Right = 1920, Bottom = 80 };
	private static readonly Rect Adjusted = new() { Left = 40, Top = 50, Right = 1900, Bottom = 100 };
	private const nint ExplorerWindow = 0x4321;

	[Fact]
	public void UsesTheInstalledManagedShellWireLayout()
	{
		Assert.Equal(40, Marshal.SizeOf<APPBARDATAV2>());
		Assert.Equal(64, Marshal.SizeOf<APPBARMSGDATAV3>());
		Assert.Equal((nint)40, Marshal.OffsetOf<APPBARMSGDATAV3>(nameof(APPBARMSGDATAV3.dwMessage)));
		Assert.Equal((nint)48, Marshal.OffsetOf<APPBARMSGDATAV3>(nameof(APPBARMSGDATAV3.hSharedMemory)));
		Assert.Equal((nint)56, Marshal.OffsetOf<APPBARMSGDATAV3>(nameof(APPBARMSGDATAV3.dwSourceProcessId)));
	}

	[Theory]
	[InlineData(2)]
	[InlineData(3)]
	public void ConvertsSharedMemoryAndWritesTheReplyToTheOriginalSender(int operation)
	{
		using var source = new SharedData();
		var message = source.Message(operation);
		message.abd.rc = default; // The shared structure, not the inline header, is authoritative.
		using var relay = new TrayAppBarPositionRelay((window, id, sender, pointer) =>
		{
			Assert.Equal(ExplorerWindow, window);
			Assert.Equal(0x004A, id);
			Assert.Equal((nint)message.abd.hWnd, sender);
			var forwarded = ReadMessage(pointer);
			Assert.Equal(operation, forwarded.dwMessage);
			Assert.NotEqual(message.hSharedMemory, forwarded.hSharedMemory);
			Assert.Equal((int)source.ProcessId, forwarded.dwSourceProcessId);
			Assert.Equal(Requested, ReadShared(forwarded).rc);
			WriteShared(forwarded, source.Value with { rc = Adjusted });
			return 17;
		});
		Assert.Equal((nint)17, relay.Forward(message, ExplorerWindow, source.ProcessId, 2000));
		Assert.Equal(Adjusted, source.Value.rc);
		Assert.Equal((long)source.Handle, message.hSharedMemory);
	}

	[Fact]
	public async Task TimeoutKeepsTheConvertedBufferAliveWithoutLateWritesOrMoreQueuedSends()
	{
		using var source = new SharedData();
		var message = source.Message(3);
		uint processId = source.ProcessId;
		nint observer = SHLockShared(source.Handle, processId);
		Assert.NotEqual(0, observer);
		using var entered = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		int sends = 0;
		using var relay = new TrayAppBarPositionRelay((_, _, _, pointer) =>
		{
			if (Interlocked.Increment(ref sends) == 1)
			{
				entered.Set();
				if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
			}
			// Deliberately read WM_COPYDATA and lock the converted handle only AFTER the caller times out.
			var forwarded = ReadMessage(pointer);
			Assert.Equal(Requested, ReadShared(forwarded).rc);
			WriteShared(forwarded, ReadShared(forwarded) with { rc = Adjusted });
			return 1;
		});
		try
		{
			var pending = Task.Run(() => relay.Forward(message, ExplorerWindow, processId));
			Assert.True(entered.Wait(TimeSpan.FromSeconds(3)));
			Assert.Equal((nint)0, await pending.WaitAsync(TimeSpan.FromSeconds(2)));
			Assert.Equal(Requested, source.Value.rc);
			var elapsed = Stopwatch.StartNew();
			Assert.Equal((nint)0, relay.Forward(message, ExplorerWindow, processId, 5000));
			Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(1));
			Assert.Equal(1, Volatile.Read(ref sends));
			source.Dispose();
			release.Set();
			using var next = new SharedData();
			Assert.True(SpinWait.SpinUntil(() => relay.Forward(next.Message(2), ExplorerWindow, processId, 2000) == 1,
				TimeSpan.FromSeconds(3)));
			Assert.Equal(Adjusted, next.Value.rc);
			Assert.Equal(Requested, Marshal.PtrToStructure<APPBARDATAV2>(observer).rc);
			Assert.Equal(2, Volatile.Read(ref sends));
		}
		finally
		{
			release.Set();
			SHUnlockShared(observer);
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void FailedOrMalformedRepliesLeaveTheSourceUntouched(bool malformed)
	{
		using var source = new SharedData();
		using var relay = new TrayAppBarPositionRelay((_, _, _, pointer) =>
		{
			WriteShared(ReadMessage(pointer), source.Value with { cbSize = malformed ? 0 : 40, rc = Adjusted });
			return malformed ? 1 : 0;
		});
		Assert.Equal((nint)0, relay.Forward(source.Message(2), ExplorerWindow, source.ProcessId, 2000));
		Assert.Equal(Requested, source.Value.rc);
	}

	[Fact]
	public void ExpiredRequestsAreNotDispatchedAfterTheCallerHasReturned()
	{
		using var source = new SharedData();
		int expiredSends = 0;
		using var relay = new TrayAppBarPositionRelay((_, _, _, pointer) =>
		{
			if (ReadMessage(pointer).dwMessage == 2) Interlocked.Increment(ref expiredSends);
			return 1;
		});
		Assert.Equal((nint)0, relay.Forward(source.Message(2), ExplorerWindow, source.ProcessId, 0));
		Assert.True(SpinWait.SpinUntil(() => relay.Forward(source.Message(3), ExplorerWindow, source.ProcessId, 2000) == 1,
			TimeSpan.FromSeconds(3)));
		Assert.Equal(0, Volatile.Read(ref expiredSends));
	}

	[Fact]
	public void InvalidSourceHandlesAndLengthsAreRejectedBeforeAnySend()
	{
		using var source = new SharedData();
		int sends = 0;
		using var relay = new TrayAppBarPositionRelay((_, _, _, _) => { sends++; return 1; });
		var valid = source.Message(2);
		Assert.Equal((nint)0, relay.Forward(valid with { hSharedMemory = 0 }, ExplorerWindow, source.ProcessId));
		Assert.Equal((nint)0, relay.Forward(valid with { hSharedMemory = -1 }, ExplorerWindow, source.ProcessId));
		Assert.Equal((nint)0, relay.Forward(valid with { dwSourceProcessId = 0 }, ExplorerWindow, source.ProcessId));
		Assert.Equal((nint)0, relay.Forward(valid with { dwSourceProcessId = int.MaxValue }, ExplorerWindow, source.ProcessId));
		Assert.Equal((nint)0, relay.Forward(valid with { dwMessage = 5 }, ExplorerWindow, source.ProcessId));
		Assert.Equal((nint)0, relay.Forward(valid, 0, source.ProcessId));
		Assert.Equal((nint)0, relay.Forward(valid, ExplorerWindow, 0));
		source.Value = source.Value with { cbSize = 1 };
		Assert.Equal((nint)0, relay.Forward(valid, ExplorerWindow, source.ProcessId));
		Assert.Equal(0, sends);
	}

	[Fact]
	public void InvalidEnvelopesReturnZeroInsteadOfFallingBackToManagedShellOrRawForwarding()
	{
		var host = (TaskbarShellHost)RuntimeHelpers.GetUninitializedObject(typeof(TaskbarShellHost));
		var handler = typeof(TaskbarShellHost).GetMethod("HandleTrayAppBarMessage", BindingFlags.NonPublic | BindingFlags.Instance)!;
		nint Invoke(COPYDATASTRUCT copy) => (nint)handler.Invoke(host, [copy, (nint)0])!;
		Assert.Equal((nint)0, Invoke(new() { cbData = 64 }));
		Assert.Equal((nint)0, Invoke(new() { lpData = 1, cbData = 63 }));
		Assert.Equal((nint)0, Invoke(new() { lpData = 1, cbData = -1 }));
		nint payload = Marshal.AllocHGlobal(64);
		try
		{
			Marshal.StructureToPtr(new APPBARMSGDATAV3 { dwMessage = 2 }, payload, false);
			Assert.Equal((nint)0, Invoke(new() { lpData = payload, cbData = 64 }));
		}
		finally
		{
			Marshal.FreeHGlobal(payload);
		}
	}

	private static APPBARMSGDATAV3 ReadMessage(nint copyPointer)
	{
		var copy = Marshal.PtrToStructure<COPYDATASTRUCT>(copyPointer);
		Assert.Equal(0, copy.dwData);
		Assert.Equal(64, copy.cbData);
		return Marshal.PtrToStructure<APPBARMSGDATAV3>(copy.lpData);
	}

	private static APPBARDATAV2 ReadShared(APPBARMSGDATAV3 message)
	{
		nint mapped = SHLockShared((nint)message.hSharedMemory, (uint)message.dwSourceProcessId);
		Assert.NotEqual(0, mapped);
		try { return Marshal.PtrToStructure<APPBARDATAV2>(mapped); }
		finally { SHUnlockShared(mapped); }
	}

	private static void WriteShared(APPBARMSGDATAV3 message, APPBARDATAV2 value)
	{
		nint mapped = SHLockShared((nint)message.hSharedMemory, (uint)message.dwSourceProcessId);
		Assert.NotEqual(0, mapped);
		try { Marshal.StructureToPtr(value, mapped, false); }
		finally { SHUnlockShared(mapped); }
	}

	private sealed class SharedData : IDisposable
	{
		internal uint ProcessId { get; } = GetCurrentProcessId();
		internal nint Handle { get; private set; }
		internal APPBARDATAV2 Value
		{
			get => ReadShared(MessageHeader);
			set => WriteShared(MessageHeader, value);
		}
		private APPBARMSGDATAV3 MessageHeader => new() { hSharedMemory = Handle, dwSourceProcessId = (int)ProcessId };

		internal SharedData()
		{
			Handle = SHAllocShared(0, 40, ProcessId);
			Assert.NotEqual(0, Handle);
			Value = new APPBARDATAV2 { cbSize = 40, hWnd = 0x1234, uEdge = 1, rc = Requested };
		}

		internal APPBARMSGDATAV3 Message(int operation) => MessageHeader with { abd = Value, dwMessage = operation };

		public void Dispose()
		{
			if (Handle != 0) SHFreeShared(Handle, ProcessId);
			Handle = 0;
		}
	}
}
