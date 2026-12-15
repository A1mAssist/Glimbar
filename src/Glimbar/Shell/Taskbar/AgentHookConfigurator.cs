using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Shell.Taskbar;

internal static class AgentHookConfigurator
{
	private static volatile bool s_hasConfiguredHooks;

	public static string GetHookConfigPath(AgentKind agentKind)
	{
		return agentKind switch
		{
			AgentKind.Claude => Path.Combine(ResolveDirectoryFromEnvironment("CLAUDE_CONFIG_DIR", Path.Combine(GetUserProfileDirectory(), ".claude")), "settings.json"),
			AgentKind.Codex => Path.Combine(ResolveDirectoryFromEnvironment("CODEX_HOME", Path.Combine(GetUserProfileDirectory(), ".codex")), "hooks.json"),
			AgentKind.Antigravity => Path.Combine(GetUserProfileDirectory(), ".gemini", "config", "hooks.json"),
			AgentKind.Custom => "",
			_ => Path.Combine(ResolveDirectoryFromEnvironment("HERMES_HOME", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hermes")), "config.yaml"),
		};
	}

	private static string GetUserProfileDirectory()
	{
		return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
	}

	public static string GetCodexHomeDirectory()
	{
		return Path.GetDirectoryName(GetHookConfigPath(AgentKind.Codex)) ?? "";
	}

	private static string ResolveDirectoryFromEnvironment(string variableName, string fallbackDirectory)
	{
		string? environmentVariable = Environment.GetEnvironmentVariable(variableName);
		if (environmentVariable == null || environmentVariable.Length <= 0)
		{
			return fallbackDirectory;
		}
		return Environment.ExpandEnvironmentVariables(environmentVariable);
	}

	public static bool HasAgentConfigDirectory(AgentKind agentKind)
	{
		return agentKind switch
		{
			AgentKind.Custom => false,
			AgentKind.Antigravity => new string[3]
			{
				"config",
				"antigravity",
				"antigravity-cli"
			}.Any((string path) => Directory.Exists(Path.Combine(GetUserProfileDirectory(), ".gemini", path))),
			_ => Directory.Exists(Path.GetDirectoryName(GetHookConfigPath(agentKind))),
		};
	}

	public static bool HasConfiguredHooks(AgentKind agentKind)
	{
		try
		{
			string configPath = GetHookConfigPath(agentKind);
			if (configPath.Length == 0 || !File.Exists(configPath))
			{
				return false;
			}
			string configText = File.ReadAllText(configPath);
			return agentKind switch
			{
				AgentKind.Claude => AgentHookInstaller.HasClaudeHooks(configText),
				AgentKind.Codex => AgentHookInstaller.HasCodexHooks(configText),
				AgentKind.Antigravity => AgentHookInstaller.HasAntigravityBlock(configText),
				_ => AgentHookInstaller.HasAntigravityConfig(configText),
			};
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Agent hooks ({agentKind}): {exception.Message}");
			return false;
		}
	}

	public static bool HasAnyConfiguredHooks()
	{
		return s_hasConfiguredHooks;
	}

	public static void RefreshHookStatus()
	{
		s_hasConfiguredHooks = Enum.GetValues<AgentKind>().Any(HasConfiguredHooks);
	}

	public static (bool Ok, string Message) InstallHooks(AgentKind agentKind, int port)
	{
		if (!HasAgentConfigDirectory(agentKind))
		{
			return (Ok: false, Message: GetAgentSetupMessage(agentKind));
		}
		return EditHookConfig(agentKind, (string text) => agentKind switch
		{
			AgentKind.Claude => AgentHookInstaller.AddClaudeHooks(text, port),
			AgentKind.Codex => AgentHookInstaller.AddCodexHooks(text, port),
			AgentKind.Antigravity => AgentHookInstaller.AddAntigravityHooks(text, port),
			_ => AgentHookInstaller.UpsertAntigravityConfig(text, port),
		});
	}

	public static (bool Ok, string Message) RemoveHooks(AgentKind agentKind)
	{
		string configPath = GetHookConfigPath(agentKind);
		if (configPath == null || configPath.Length <= 0 || !File.Exists(configPath))
		{
			return (Ok: true, Message: "");
		}
		return EditHookConfig(agentKind, (string configText) => agentKind switch
		{
			AgentKind.Claude => AgentHookInstaller.RemoveClaudeHooks(configText),
			AgentKind.Codex => AgentHookInstaller.RemoveCodexHooks(configText),
			AgentKind.Antigravity => AgentHookInstaller.RemoveAntigravityBlock(configText),
			_ => AgentHookInstaller.RemoveAntigravityConfig(configText),
		});
	}

	public static void UpdateConfiguredHookPorts(int port)
	{
		AgentKind[] values = Enum.GetValues<AgentKind>();
		foreach (AgentKind agentKind in values)
		{
			if (HasConfiguredHooks(agentKind))
			{
				InstallHooks(agentKind, port);
			}
		}
	}

	private static (bool Ok, string Message) EditHookConfig(AgentKind agentKind, Func<string, string?> edit)
	{
		string configPath = GetHookConfigPath(agentKind);
		try
		{
			string originalConfig = (File.Exists(configPath) ? File.ReadAllText(configPath) : "");
			string? updatedConfig = edit(originalConfig);
			if (updatedConfig == null)
			{
				return (Ok: false, Message: "Glimbar couldn't safely update the hooks. Your settings file is unchanged.");
			}
			if (updatedConfig == originalConfig)
			{
				return (Ok: true, Message: "");
			}
			string backupPath = configPath + ".glimbar-backup";
			if (File.Exists(configPath) && !File.Exists(backupPath))
			{
				File.Copy(configPath, backupPath);
			}
			string? directoryName = Path.GetDirectoryName(configPath);
			if (directoryName != null && directoryName.Length > 0)
			{
				Directory.CreateDirectory(directoryName);
			}
			string temporaryPath = configPath + ".glimbar-tmp";
			File.WriteAllText(temporaryPath, updatedConfig);
			File.Move(temporaryPath, configPath, overwrite: true);
			RefreshHookStatus();
			AppLogger.Log($"Agent hooks ({agentKind}): {configPath} updated");
			return (Ok: true, Message: "");
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is JsonException)
		{
			AppLogger.Log($"Agent hooks ({agentKind}): {exception.Message}");
			return (Ok: false, Message: (exception is JsonException) ? "Its settings file isn't valid JSON, so Glimbar left it alone." : ("Glimbar couldn't write its settings file: " + exception.Message));
		}
	}

	private static string GetAgentSetupMessage(AgentKind agentKind)
	{
		return agentKind switch
		{
			AgentKind.Claude => "Claude Code isn't set up on this PC yet: run claude once, then connect.",
			AgentKind.Codex => "Codex isn't set up on this PC yet: run codex once, then connect.",
			AgentKind.Antigravity => "Antigravity isn't set up on this PC yet: open it once, then connect.",
			_ => "Hermes isn't set up on this PC yet: run hermes once, then connect.",
		};
	}
}
