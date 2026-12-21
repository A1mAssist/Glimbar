using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Glimbar.Platform.Windows;

internal sealed class ProcessLoopbackAudioCapture : IDisposable
{
	private const string ProcessLoopbackDevice = "VAD\\Process_Loopback";
	private const int AudioClientActivationProcessLoopback = 1;
	private const int IncludeTargetProcessTree = 0;
	private const ushort VtBlob = 65;
	private const uint StreamFlagsLoopback = 0x00020000u;
	private const uint StreamFlagsAutoConvertPcm = 0x80000000u;
	private const uint StreamFlagsSrcDefaultQuality = 0x08000000u;

	private readonly AudioClient _client;
	private readonly AudioCaptureClient _capture;
	private byte[] _packetBuffer = new byte[16 * 1024];
	private bool _disposed;

	public WaveFormat Format { get; }

	private ProcessLoopbackAudioCapture(AudioClient client, AudioCaptureClient capture, WaveFormat format)
	{
		_client = client;
		_capture = capture;
		Format = format;
	}

	public static ProcessLoopbackAudioCapture Start(int processId)
	{
		if (processId <= 0)
			throw new ArgumentOutOfRangeException(nameof(processId));
		WaveFormat[] formats =
		[
			WaveFormat.CreateIeeeFloatWaveFormat(48000, 2),
			WaveFormat.CreateIeeeFloatWaveFormat(44100, 2),
			new WaveFormat(48000, 16, 2),
			new WaveFormat(44100, 16, 2)
		];
		AudioClientStreamFlags[] flagSets =
		[
			(AudioClientStreamFlags)(StreamFlagsLoopback | StreamFlagsAutoConvertPcm | StreamFlagsSrcDefaultQuality),
			AudioClientStreamFlags.Loopback
		];
		Exception? lastError = null;
		foreach (WaveFormat format in formats)
		{
			foreach (AudioClientStreamFlags flags in flagSets)
			{
				AudioClient? client = null;
				AudioCaptureClient? capture = null;
				try
				{
					client = Activate(processId);
					client.Initialize(AudioClientShareMode.Shared, flags, 200000, 0, format, Guid.Empty);
					capture = client.AudioCaptureClient;
					client.Start();
					return new ProcessLoopbackAudioCapture(client, capture, format);
				}
				catch (Exception exception)
				{
					lastError = exception;
					try { client?.Stop(); } catch { }
					capture?.Dispose();
					client?.Dispose();
				}
			}
		}
		throw lastError ?? new InvalidOperationException("Process loopback activation failed.");
	}

	public bool TryRead(out ReadOnlySpan<byte> data, out bool silent)
	{
		data = default;
		silent = false;
		if (_disposed || _capture.GetNextPacketSize() <= 0)
			return false;
		nint buffer = _capture.GetBuffer(out int frames, out AudioClientBufferFlags flags);
		if (frames <= 0 || buffer == 0)
		{
			_capture.ReleaseBuffer(Math.Max(0, frames));
			return false;
		}
		try
		{
			int bytes = checked(frames * Format.BlockAlign);
			if (_packetBuffer.Length < bytes)
				_packetBuffer = new byte[bytes];
			silent = (flags & AudioClientBufferFlags.Silent) != 0;
			if (silent)
				Array.Clear(_packetBuffer, 0, bytes);
			else
				Marshal.Copy(buffer, _packetBuffer, 0, bytes);
			data = _packetBuffer.AsSpan(0, bytes);
			return true;
		}
		finally
		{
			_capture.ReleaseBuffer(frames);
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		try { _client.Stop(); } catch { }
		_capture.Dispose();
		_client.Dispose();
	}

	private static AudioClient Activate(int processId)
	{
		int activationSize = Marshal.SizeOf<AudioClientActivationParams>();
		nint activationPointer = Marshal.AllocHGlobal(activationSize);
		nint variantPointer = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
		try
		{
			var activation = new AudioClientActivationParams
			{
				ActivationType = AudioClientActivationProcessLoopback,
				TargetProcessId = (uint)processId,
				ProcessLoopbackMode = IncludeTargetProcessTree
			};
			Marshal.StructureToPtr(activation, activationPointer, false);
			var blob = new PropVariantBlob
			{
				Vt = VtBlob,
				BlobSize = (uint)activationSize,
				BlobData = activationPointer
			};
			Marshal.StructureToPtr(blob, variantPointer, false);
			var handler = new ActivationHandler();
			Guid iid = typeof(IAudioClient).GUID;
			int hr = ActivateAudioInterfaceAsync(ProcessLoopbackDevice, ref iid, variantPointer, handler, out IActivateAudioInterfaceAsyncOperation? operation);
			if (hr != 0)
				Marshal.ThrowExceptionForHR(hr);
			if (!handler.Completed.Wait(4000))
				throw new TimeoutException("Process loopback activation timed out.");
			IActivateAudioInterfaceAsyncOperation? completedOperation = handler.Operation ?? operation;
			if (completedOperation is null)
				throw new InvalidOperationException("Process loopback activation returned no operation.");
			completedOperation.GetActivateResult(out int activationResult, out object activatedInterface);
			if (activationResult != 0)
				Marshal.ThrowExceptionForHR(activationResult);
			if (activatedInterface is not IAudioClient audioClient)
				throw new InvalidCastException("Process loopback did not return an audio client.");
			return new AudioClient(audioClient);
		}
		finally
		{
			Marshal.FreeHGlobal(variantPointer);
			Marshal.FreeHGlobal(activationPointer);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct AudioClientActivationParams
	{
		public int ActivationType;
		public uint TargetProcessId;
		public int ProcessLoopbackMode;
	}

	[StructLayout(LayoutKind.Explicit, Size = 24)]
	private struct PropVariantBlob
	{
		[FieldOffset(0)]
		public ushort Vt;

		[FieldOffset(8)]
		public uint BlobSize;

		[FieldOffset(16)]
		public nint BlobData;
	}

	[ComVisible(true)]
	[ClassInterface(ClassInterfaceType.None)]
	private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler
	{
		public readonly ManualResetEventSlim Completed = new(false);
		public IActivateAudioInterfaceAsyncOperation? Operation;

		public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
		{
			Operation = activateOperation;
			Completed.Set();
		}
	}

	[DllImport("mmdevapi.dll", EntryPoint = "ActivateAudioInterfaceAsync", ExactSpelling = true, PreserveSig = true)]
	private static extern int ActivateAudioInterfaceAsync(
		[MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
		ref Guid riid,
		nint activationParams,
		[In] IActivateAudioInterfaceCompletionHandler completionHandler,
		out IActivateAudioInterfaceAsyncOperation? operation);
}
