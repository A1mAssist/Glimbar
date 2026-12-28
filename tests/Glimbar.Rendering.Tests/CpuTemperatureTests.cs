using System.ComponentModel;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Platform.Windows;
using Xunit;
using static Glimbar.Platform.Windows.CpuTemperatureProtocol;
using static Glimbar.Platform.Windows.CpuTemperatureStatus;

namespace Glimbar.Tests;

public sealed class CpuTemperatureTests
{
	[Fact]
	public void OptInIsLocalAndOldOrUnknownValuesAreOff()
	{
		Assert.Equal("off", AppSettings.ParseStoredJson("{}")!.CpuTemperatureMode);
		Assert.Equal("off", AppSettings.ParseStoredJson("""{"CpuTemperatureMode":"other"}""")!.CpuTemperatureMode);
		foreach (var mode in new[] { "prompt", "automatic" })
		{
			var settings = new AppSettings { CpuTemperatureMode = mode };
			var json = JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings);
			Assert.Equal(mode, AppSettings.ParseStoredJson(json)!.CpuTemperatureMode);
			Assert.DoesNotContain("CpuTemperatureMode", System.Text.Encoding.UTF8.GetString(AppSettings.Transfer.Export(settings)));
		}
	}

	[Fact]
	public async Task MissingDriverNeverRequestsElevationAndAllowsDisabling()
	{
		int requests = 0;
		using var monitor = new CpuTemperatureMonitor
		{
			DriverInstalled = () => false,
			StartElevated = _ => { requests++; throw new Win32Exception(1223); },
			RunInstalledTask = () => requests++
		};
		Assert.Equal((false, MissingDriver), await monitor.ChangeAsync("off", "prompt"));
		Assert.Equal((false, MissingDriver), await monitor.ChangeAsync("off", "automatic"));
		Assert.Equal((true, Off), await monitor.ChangeAsync("prompt", "off"));
		Assert.Equal(0, requests);
		Assert.Null(monitor.ReadIfDue());
	}

	[Theory]
	[InlineData("off", "prompt", "--serve")]
	[InlineData("off", "automatic", "--install")]
	[InlineData("automatic", "off", "--remove")]
	[InlineData("automatic", "prompt", "--remove-and-serve")]
	public async Task CanceledChangeKeepsPreviousMode(string before, string after, string command)
	{
		var requested = new List<string>();
		using var monitor = new CpuTemperatureMonitor
		{
			DriverInstalled = () => true,
			StartElevated = arg => { requested.Add(arg); throw new Win32Exception(1223); }
		};
		Assert.Equal((false, Canceled), await monitor.ChangeAsync(before, after));
		Assert.Equal([command], requested);
	}

	[Fact]
	public async Task AutomaticStartupDoesNotRepairOrPromptWhenTaskIsMissing()
	{
		int prompts = 0;
		using var monitor = new CpuTemperatureMonitor
		{
			SessionPipeName = Guid.NewGuid().ToString("N"),
			DriverInstalled = () => true,
			StartElevated = _ => { prompts++; throw new Win32Exception(1223); },
			RunInstalledTask = () => throw new InvalidOperationException("no task")
		};
		Assert.Equal((false, NeedsSetup), await monitor.ChangeAsync("automatic", "automatic", interactive: false));
		Assert.Equal(0, prompts);
		Assert.Equal((false, Canceled), await monitor.ChangeAsync("automatic", "automatic"));
		Assert.Equal(1, prompts);
	}

	[Fact]
	public void TaskCanOnlyLaunchTheProtectedHelperAsTheInteractiveUser()
	{
		dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
		service.Connect();
		dynamic task = BackgroundTask.BuildDefinition(service);
		Assert.Equal(0, (int)task.Triggers.Count);
		Assert.Equal(3, (int)task.Principal.LogonType);
		Assert.Equal(1, (int)task.Principal.RunLevel);
		Assert.Equal(1, (int)task.Actions.Count);
		Assert.Equal(InstalledPath, (string)task.Actions[1].Path);
		Assert.Equal("--serve " + Sid, (string)task.Actions[1].Arguments);
		Assert.False((bool)task.Settings.DisallowStartIfOnBatteries);
		Assert.False((bool)task.Settings.StopIfGoingOnBatteries);
	}

	[Fact]
	public async Task SessionAcceptsOnlySensorReadingsAndDisconnectsOnShutdown()
	{
		using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
		var token = deadline.Token;
		var pipeName = Guid.NewGuid().ToString("N");
		using var helper = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
			TokenImpersonationLevel.Anonymous);
		using var monitor = new CpuTemperatureMonitor
		{
			SessionPipeName = pipeName,
			DriverInstalled = () => true,
			RunInstalledTask = () => helper.Connect(2000),
			StartElevated = _ => throw new Win32Exception(1223)
		};
		var connection = monitor.ChangeAsync("automatic", "automatic", interactive: false);
		byte[] reply = [(byte)Ready, .. BitConverter.GetBytes(62f)];
		while (!helper.IsConnected) await Task.Delay(10, token);
		await helper.WriteAsync(reply, token);
		Assert.Equal((true, Ready), await connection.WaitAsync(token));
		Assert.Equal(62f, monitor.ReadIfDue());
		Assert.Equal((false, Canceled), await monitor.ChangeAsync("automatic", "off"));
		Assert.Equal(62f, monitor.ReadIfDue());
		await Task.Delay(950, token);
		monitor.ReadIfDue();
		var request = new byte[1];
		await helper.ReadExactlyAsync(request, token);
		Assert.Equal(Read, request[0]);
		await helper.WriteAsync(new byte[ReplySize], token);
		while (monitor.Status == Ready) await Task.Delay(10, token);
		Assert.Equal(Failed, monitor.Status);
		Assert.Null(monitor.ReadIfDue());
		monitor.Dispose();
		Assert.Equal(0, await helper.ReadAsync(request, token));
	}
}
