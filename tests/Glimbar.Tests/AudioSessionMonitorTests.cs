using System.Collections;
using System.Reflection;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Windows;

namespace Glimbar.Tests;

public sealed class AudioSessionMonitorTests
{
	private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	[Fact]
	public void SnapshotPublishesBeforeNotificationAndKeepsUsersWhenUnavailable()
	{
		var monitor = new AudioSessionMonitor((_, work) => work());
		var publish = typeof(AudioSessionMonitor).GetMethod("PublishSnapshot", PrivateInstance)!
			.CreateDelegate<Action<MicSnapshot, IReadOnlyList<string>?>>(monitor);
		var notifications = new List<AudioSessionMonitor.AudioSnapshot>();
		monitor.SnapshotChanged += () => notifications.Add(new(monitor.MicSnapshot, monitor.GetMicrophoneAppIds()));
		Assert.Equal(MicSnapshot.Unavailable, monitor.MicSnapshot);
		Assert.Empty(monitor.GetMicrophoneAppIds());

		string[] users = ["First", "Second"];
		var active = new MicSnapshot(true, false, true, "First", true);
		publish(active, users);
		publish(active, ["FIRST", "second"]);
		Assert.Same(users, monitor.GetMicrophoneAppIds());
		publish(active with { Muted = true }, ["first", "second"]);
		Assert.True(monitor.IsMuted());
		string[] reordered = ["Second", "First"];
		publish(active with { Muted = true }, reordered);
		publish(MicSnapshot.Unavailable, null);
		publish(MicSnapshot.Unavailable, null);
		monitor.Dispose();

		Assert.Collection(notifications,
			first => Assert.Equal(new AudioSessionMonitor.AudioSnapshot(active, users), first),
			muted => Assert.Equal(new AudioSessionMonitor.AudioSnapshot(active with { Muted = true }, users), muted),
			changed => Assert.Same(reordered, changed.Users),
			unavailable => Assert.Equal(new AudioSessionMonitor.AudioSnapshot(MicSnapshot.Unavailable, reordered), unavailable));
	}

	[Fact]
	public void MuteMemoryNotifiesForNewInstancesEvenWhenTheRecordsCompareEqual()
	{
		var monitor = new AudioSessionMonitor((_, work) => work());
		var update = typeof(AudioSessionMonitor).GetMethod("SetMuteMemory", PrivateInstance)!
			.CreateDelegate<Action<MicMuteMemory>>(monitor);
		var changes = new List<MicMuteMemory>();
		monitor.MuteMemoryChanged += changes.Add;
		var muted = new MicMuteMemory(true, ["capture-1"]);
		var copy = muted with { };

		update(MicMuteMemory.Empty);
		update(muted);
		update(muted);
		update(copy);
		monitor.Dispose();

		Assert.Collection(changes, first => Assert.Same(muted, first), second => Assert.Same(copy, second));
	}

	[Fact]
	public void DeviceCallbacksFilterDefaultRoleButForwardEveryDeviceListChange()
	{
		var monitor = new AudioSessionMonitor((_, work) => work());
		int changes = 0;
		monitor.DevicesChanged += () => changes++;
		var onDefault = typeof(AudioSessionMonitor).GetMethod(nameof(AudioSessionMonitor.OnDefaultDeviceChanged))!;
		var parameters = onDefault.GetParameters();
		void ChangeDefault(string flow, string role) => onDefault.Invoke(monitor,
			[Enum.Parse(parameters[0].ParameterType, flow), Enum.Parse(parameters[1].ParameterType, role), "test"]);

		ChangeDefault("Render", "Communications");
		ChangeDefault("Capture", "Console");
		ChangeDefault("Capture", "Multimedia");
		typeof(AudioSessionMonitor).GetMethod(nameof(AudioSessionMonitor.OnPropertyValueChanged))!.Invoke(monitor, ["test", null]);
		Assert.Equal(0, changes);
		ChangeDefault("Capture", "Communications");
		Assert.Equal(1, changes);
		monitor.OnDeviceAdded("test");
		monitor.OnDeviceRemoved("test");
		typeof(AudioSessionMonitor).GetMethod(nameof(AudioSessionMonitor.OnDeviceStateChanged))!.Invoke(monitor, ["test", null]);
		Assert.Equal(4, changes);

		monitor.Dispose();
		ChangeDefault("Capture", "Communications");
		monitor.OnDeviceAdded("late");
		monitor.OnDeviceRemoved("late");
		Assert.Equal(4, changes);
	}

	[Fact]
	public void MuteNotificationsRaiseEachRequestButOnlyQueueOnePendingRefresh()
	{
		var work = new Queue<Action>();
		var monitor = new AudioSessionMonitor((_, action) => work.Enqueue(action));
		var onVolume = typeof(AudioSessionMonitor).GetMethod("OnCaptureVolumeChanged", PrivateInstance)!;
		Type notificationType = onVolume.GetParameters()[0].ParameterType;
		void Notify(bool muted) => onVolume.Invoke(monitor,
			[Activator.CreateInstance(notificationType, Guid.Empty, muted, 0.5f, new float[] { 0.5f }, Guid.Empty)]);
		int refreshes = 0;
		monitor.RefreshRequested += () => refreshes++;

		Notify(false);
		monitor.DispatchPendingRefresh();
		Assert.Equal(0, refreshes);
		Assert.Empty(work);
		Notify(true);
		Notify(true);
		Assert.Equal(2, refreshes);
		Assert.Empty(work);
		monitor.DispatchPendingRefresh();
		monitor.DispatchPendingRefresh();
		Assert.Single(work);
		work.Dequeue()();
		monitor.DispatchPendingRefresh();
		Assert.Empty(work);

		monitor.Dispose();
		Notify(true);
		Assert.Equal(2, refreshes);
		work.Dequeue()();
		Assert.Empty(work);
	}

	[Fact]
	public void IgnoredAppChangesRefreshDirectlyAndPreserveOrderSensitivity()
	{
		var work = new Queue<Action>();
		var monitor = new AudioSessionMonitor((_, action) => work.Enqueue(action));
		int refreshes = 0;
		monitor.RefreshRequested += () => refreshes++;

		monitor.SetIgnoredApps(["One", "Two"]);
		Assert.Single(work);
		work.Dequeue()();
		monitor.SetIgnoredApps(["one", "TWO"]);
		Assert.Empty(work);
		monitor.SetIgnoredApps(["two", "one"]);
		Assert.Single(work);
		work.Dequeue()();
		Assert.Equal(0, refreshes);
		monitor.Dispose();
		work.Dequeue()();
	}

	[Fact]
	public void RebindAndPeakReadsHaveIndependentQueueFlagsAndStopAfterDispose()
	{
		var work = new Queue<Action>();
		var monitor = new AudioSessionMonitor((_, action) => work.Enqueue(action));
		monitor.RequestDeviceRebind();
		monitor.RequestDeviceRebind();
		Assert.Equal(0f, monitor.GetLatestPeakLevel());
		Assert.Equal(0f, monitor.GetLatestPeakLevel());
		Assert.Equal(2, work.Count);

		// Without StartMonitoring the rebind has no enumerator and cannot access a device.
		work.Dequeue()();
		work.Dequeue()();
		monitor.RequestDeviceRebind();
		Assert.Equal(0f, monitor.GetLatestPeakLevel());
		monitor.Dispose();
		monitor.Dispose();
		Assert.Equal(3, work.Count);
		while (work.TryDequeue(out var action))
			action();
		monitor.RequestDeviceRebind();
		Assert.Equal(0f, monitor.GetLatestPeakLevel());
		Assert.Empty(work);
	}

	[Fact]
	public void SessionSubscriptionForwardsOnlyStateAndDisconnectThenUnregistersTheSameClient()
	{
		var session = CreateSession();
		int changes = 0;
		using (var sink = Subscribe(session, () => changes++))
		{
			var sinkType = sink.GetType();
			Assert.NotNull(session.Registered);
			Assert.Null(session.Unregistered);
			sinkType.GetMethod("OnVolumeChanged")!.Invoke(sink, [0.25f, true]);
			sinkType.GetMethod("OnDisplayNameChanged")!.Invoke(sink, ["app"]);
			sinkType.GetMethod("OnIconPathChanged")!.Invoke(sink, ["icon"]);
			sinkType.GetMethod("OnChannelVolumeChanged")!.Invoke(sink, [0u, IntPtr.Zero, 0u]);
			sinkType.GetMethod("OnGroupingParamChanged")!.Invoke(sink, [Guid.Empty]);
			Assert.Equal(0, changes);
			sinkType.GetMethod("OnStateChanged")!.Invoke(sink, [null]);
			Assert.Equal(1, changes);
			sinkType.GetMethod("OnSessionDisconnected")!.Invoke(sink, [null]);
			Assert.Equal(2, changes);
		}
		Assert.Same(session.Registered, session.Unregistered);
	}

	[Fact]
	public void FailedRegistrationReleasesTheControlAndRethrows()
	{
		var session = CreateSession();
		session.FailRegistration = true;
		var error = Assert.Throws<TargetInvocationException>(() => Subscribe(session, () => { }));
		Assert.IsType<InvalidOperationException>(error.InnerException);
		Assert.NotNull(session.Registered);
		Assert.Same(session.Registered, session.Unregistered);
	}

	[Fact]
	public void OnlyNewSessionsRescanSubscriptionsAndShutdownReleasesTheRestOnTheQueue()
	{
		var work = new Queue<Action>();
		var monitor = new AudioSessionMonitor((_, action) => work.Enqueue(action));
		var subscriptions = (IList)typeof(AudioSessionMonitor).GetField("_sessionSinks", PrivateInstance)!.GetValue(monitor)!;
		var first = CreateSession();
		subscriptions.Add(Subscribe(first, () => { }));
		monitor.SetIgnoredApps(["ignored"]);
		work.Dequeue()();
		Assert.Null(first.Unregistered);

		int refreshes = 0;
		monitor.RefreshRequested += () => refreshes++;
		typeof(AudioSessionMonitor).GetMethod("OnSessionCreated", PrivateInstance)!.Invoke(monitor, [null, null]);
		Assert.Equal(1, refreshes);
		monitor.DispatchPendingRefresh();
		Assert.Null(first.Unregistered);
		work.Dequeue()();
		Assert.Same(first.Registered, first.Unregistered);
		Assert.Empty(subscriptions);

		var second = CreateSession();
		subscriptions.Add(Subscribe(second, () => { }));
		monitor.Dispose();
		Assert.Null(second.Unregistered);
		work.Dequeue()();
		Assert.Same(second.Registered, second.Unregistered);
		Assert.Empty(subscriptions);
	}

	// Wrap a managed stand-in with the bundled NAudio control. No endpoint is opened.
	private static readonly ConstructorInfo SinkConstructor = typeof(AudioSessionMonitor)
		.GetNestedType("AudioSessionEventsSink", BindingFlags.NonPublic)!.GetConstructors().Single();
	private static readonly ConstructorInfo ControlConstructor = SinkConstructor.GetParameters()[0]
		.ParameterType.GetConstructors().Single();

	private static SessionProxy CreateSession() =>
		(SessionProxy)DispatchProxy.Create(ControlConstructor.GetParameters()[0].ParameterType, typeof(SessionProxy));

	private static IDisposable Subscribe(SessionProxy session, Action refresh) =>
		(IDisposable)SinkConstructor.Invoke([ControlConstructor.Invoke([session]), refresh]);

	public class SessionProxy : DispatchProxy
	{
		public bool FailRegistration { get; set; }
		public object? Registered { get; private set; }
		public object? Unregistered { get; private set; }

		protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			switch (targetMethod!.Name)
			{
				case "RegisterAudioSessionNotification":
					Registered = args![0];
					if (FailRegistration)
						throw new InvalidOperationException("Test session unavailable");
					break;
				case "UnregisterAudioSessionNotification":
					Unregistered = args![0];
					break;
				default:
					throw new InvalidOperationException(targetMethod.Name);
			}
			return 0;
		}
	}
}
