using System;
using System.IO;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

internal sealed record ObsConfig
{
	public bool Installed { get; set; }

	public bool ServerEnabled { get; set; }

	public int Port { get; set; }

	public bool AuthRequired { get; set; }

	public string Password { get; set; }

	public static readonly ObsConfig NotInstalled = new ObsConfig(false, false, 4455, false, "");

	public ObsConfig(bool installed, bool serverEnabled, int port, bool authRequired, string password)
	{
		this.Installed = installed;
		this.ServerEnabled = serverEnabled;
		this.Port = port;
		this.AuthRequired = authRequired;
		this.Password = password;
	}

	private static string GetObsDirectory()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio");
	}

	private static string GetWebSocketConfigPath()
	{
		return Path.Combine(GetObsDirectory(), "plugin_config", "obs-websocket", "config.json");
	}

	public static ObsConfig LoadObsConfig()
	{
		try
		{
			if (!Directory.Exists(GetObsDirectory()))
			{
				return NotInstalled;
			}
			if (!File.Exists(GetWebSocketConfigPath()))
			{
				return new ObsConfig(true, false, 4455, false, "");
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(GetWebSocketConfigPath()));
			var settings = jsonDocument.RootElement;
			bool IsEnabled(string key) => settings.TryGetProperty(key, out var settingValue) && settingValue.ValueKind == JsonValueKind.True;
			int port = settings.TryGetProperty("server_port", out var portValue) && portValue.TryGetInt32(out var number) ? number : 4455;
			string password = settings.TryGetProperty("server_password", out var passwordValue) && passwordValue.ValueKind == JsonValueKind.String
				? passwordValue.GetString() ?? "" : "";
			return new ObsConfig(true, IsEnabled("server_enabled"), port, IsEnabled("auth_required"), password);
		}
		catch (Exception exception)
		{
			AppLogger.Log("OBS settings unreadable: " + exception.Message);
			return new ObsConfig(true, false, 4455, false, "");
		}
	}

	public string GetSetupMessage()
	{
		if (Installed)
		{
			if (ServerEnabled)
			{
				return GlimbarLocalization.TranslateFormat("Found OBS on this PC: port {0}, password read from OBS. Nothing to set up.", Port);
			}
			return GlimbarLocalization.Translate("In OBS, open Tools > WebSocket Server Settings and tick Enable WebSocket server. Nothing else is needed.");
		}
		return GlimbarLocalization.Translate("OBS Studio is not installed on this PC.");
	}

	public void Deconstruct(
		out bool installed,
		out bool serverEnabled,
		out int port,
		out bool authRequired,
		out string password)
	{
		installed = Installed;
		serverEnabled = ServerEnabled;
		port = Port;
		authRequired = AuthRequired;
		password = Password;
	}

}
