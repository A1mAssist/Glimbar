using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;

namespace Glimbar.Shell.Taskbar;

internal static class AgentHookConfigurator
{
	private const string ManagedJavaScriptFile = "glimbar-agent.js";
	private const string DeepSeekJavaScriptFile = "glimbar-agent.mjs";
	private static volatile bool s_hasConfiguredHooks;

	public static string GetHookConfigPath(AgentKind agentKind)
	{
		return agentKind switch
		{
			AgentKind.Claude => Path.Combine(ResolveDirectoryFromEnvironment("CLAUDE_CONFIG_DIR", Path.Combine(GetUserProfileDirectory(), ".claude")), "settings.json"),
			AgentKind.Codex => Path.Combine(ResolveDirectoryFromEnvironment("CODEX_HOME", Path.Combine(GetUserProfileDirectory(), ".codex")), "hooks.json"),
			AgentKind.Antigravity => Path.Combine(GetUserProfileDirectory(), ".gemini", "config", "hooks.json"),
			AgentKind.OhMyPi => Path.Combine(GetOhMyPiAgentDirectory(), "extensions", "glimbar.js"),
			AgentKind.DeepSeekHarness => Path.Combine(GetDeepSeekHomeDirectory(), "cordis.patch.yml"),
			AgentKind.OpenCode => Path.Combine(GetOpenCodeConfigDirectory(), "plugins", ManagedJavaScriptFile),
			AgentKind.ZCode => Path.Combine(GetUserProfileDirectory(), ".zcode", "cli", "config.json"),
			AgentKind.Pi => Path.Combine(GetPiAgentDirectory(), "extensions", "glimbar.js"),
			AgentKind.Kiki => Path.Combine(GetKikiHomeDirectory(), "config.toml"),
			_ => "",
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

	private static string GetOhMyPiAgentDirectory()
	{
		string home = GetUserProfileDirectory();
		string configDirName = Environment.GetEnvironmentVariable("PI_CONFIG_DIR") ?? "";
		configDirName = configDirName.Trim().TrimStart('/', '\\');
		if (configDirName.Length == 0)
			configDirName = ".omp";
		string baseRoot = Path.Combine(home, configDirName);
		string? selectedProfile = Environment.GetEnvironmentVariable("OMP_PROFILE");
		if (selectedProfile == null)
			selectedProfile = Environment.GetEnvironmentVariable("PI_PROFILE");
		string? profile = NormalizeOhMyPiProfile(selectedProfile);
		if (profile != null)
			return Path.Combine(baseRoot, "profiles", profile, "agent");
		string defaultAgent = Path.Combine(baseRoot, "agent");
		string? agentOverride = Environment.GetEnvironmentVariable("PI_CODING_AGENT_DIR");
		return string.IsNullOrWhiteSpace(agentOverride) ? defaultAgent : ResolveUserPath(agentOverride, defaultAgent);
	}

	private static string GetPiAgentDirectory()
	{
		string home = GetUserProfileDirectory();
		string fallback = Path.Combine(home, ".pi", "agent");
		string? overrideDirectory = Environment.GetEnvironmentVariable("PI_CODING_AGENT_DIR");
		return string.IsNullOrWhiteSpace(overrideDirectory) ? fallback : ResolveUserPath(overrideDirectory, fallback);
	}

	private static string GetKikiHomeDirectory()
	{
		string home = GetUserProfileDirectory();
		string fallback = Path.Combine(home, ".kiki");
		string? overrideDirectory = Environment.GetEnvironmentVariable("KIKI_HOME");
		return string.IsNullOrWhiteSpace(overrideDirectory) ? fallback : ResolveUserPath(overrideDirectory, fallback);
	}

	private static string? NormalizeOhMyPiProfile(string? profile)
	{
		if (string.IsNullOrWhiteSpace(profile))
			return null;
		string normalized = profile.Trim();
		if (normalized.Equals("default", StringComparison.OrdinalIgnoreCase))
			return null;
		if (normalized is "." or ".." || normalized.EndsWith('.')
			|| normalized.IndexOfAny(['/', '\\']) >= 0 || normalized.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
			return null;
		return normalized;
	}

	private static string GetOpenCodeConfigDirectory()
	{
		string home = GetUserProfileDirectory();
		string fallback = Path.Combine(home, ".config", "opencode");
		string? overrideDirectory = Environment.GetEnvironmentVariable("OPENCODE_CONFIG_DIR");
		if (!string.IsNullOrWhiteSpace(overrideDirectory))
			return ResolveUserPath(overrideDirectory, fallback);
		string? xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
		string configRoot = string.IsNullOrWhiteSpace(xdgConfig)
			? Path.Combine(home, ".config")
			: ResolveUserPath(xdgConfig, Path.Combine(home, ".config"));
		return Path.Combine(configRoot, "opencode");
	}

	private static string GetDeepSeekHomeDirectory()
	{
		string home = GetUserProfileDirectory();
		string fallback = Path.Combine(home, ".dsh");
		string? overrideDirectory = Environment.GetEnvironmentVariable("DSH_HOME");
		return string.IsNullOrWhiteSpace(overrideDirectory) ? fallback : ResolveUserPath(overrideDirectory, fallback);
	}

	private static string GetDeepSeekBridgePath()
	{
		return Path.Combine(GetDeepSeekHomeDirectory(), "glimbar", DeepSeekJavaScriptFile);
	}

	private static string ResolveUserPath(string path, string fallback)
	{
		try
		{
			string expanded = Environment.ExpandEnvironmentVariables(path.Trim());
			string home = GetUserProfileDirectory();
			if (expanded == "~")
				expanded = home;
			else if (expanded.StartsWith("~\\", StringComparison.Ordinal) || expanded.StartsWith("~/", StringComparison.Ordinal))
				expanded = Path.Combine(home, expanded[2..]);
			return Path.GetFullPath(Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(home, expanded));
		}
		catch (Exception error) when (error is ArgumentException || error is NotSupportedException || error is PathTooLongException)
		{
			return fallback;
		}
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
			AgentKind.OhMyPi => Directory.Exists(GetOhMyPiAgentDirectory()),
			AgentKind.DeepSeekHarness => Directory.Exists(GetDeepSeekHomeDirectory()),
			AgentKind.OpenCode => Directory.Exists(GetOpenCodeConfigDirectory()),
			AgentKind.Pi => Directory.Exists(GetPiAgentDirectory()),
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
				AgentKind.OhMyPi => AgentHookInstaller.IsManagedBridge(configText, agentKind),
				AgentKind.DeepSeekHarness => AgentHookInstaller.HasDeepSeekPlugin(configText)
					&& ReadManagedBridge(GetDeepSeekBridgePath(), agentKind),
				AgentKind.OpenCode => AgentHookInstaller.IsManagedBridge(configText, agentKind),
				AgentKind.ZCode => AgentHookInstaller.HasZCodeHooks(configText),
				AgentKind.Pi => AgentHookInstaller.IsManagedBridge(configText, agentKind),
				AgentKind.Kiki => AgentHookInstaller.HasKikiHooks(configText),
				_ => false,
			};
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Agent hooks ({agentKind}): {exception.Message}");
			return false;
		}
	}

	private static bool ReadManagedBridge(string path, AgentKind kind)
	{
		return File.Exists(path) && AgentHookInstaller.IsManagedBridge(File.ReadAllText(path), kind);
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
		return agentKind switch
		{
			AgentKind.OhMyPi or AgentKind.OpenCode or AgentKind.Pi => InstallManagedBridge(agentKind, port),
			AgentKind.DeepSeekHarness => InstallDeepSeek(port),
			_ => EditHookConfig(agentKind, (string text) => agentKind switch
			{
				AgentKind.Claude => AgentHookInstaller.AddClaudeHooks(text, port),
				AgentKind.Codex => AgentHookInstaller.AddCodexHooks(text, port),
				AgentKind.Antigravity => AgentHookInstaller.AddAntigravityHooks(text, port),
				AgentKind.ZCode => AgentHookInstaller.AddZCodeHooks(text, port),
				AgentKind.Kiki => AgentHookInstaller.AddKikiHooks(text, port),
				_ => null,
			})
		};
	}

	public static (bool Ok, string Message) RemoveHooks(AgentKind agentKind)
	{
		if (agentKind is AgentKind.OhMyPi or AgentKind.OpenCode or AgentKind.Pi)
		{
			return RemoveManagedBridge(agentKind);
		}
		if (agentKind == AgentKind.DeepSeekHarness)
		{
			return RemoveDeepSeek();
		}
		string configPath = GetHookConfigPath(agentKind);
		if (configPath.Length <= 0 || !File.Exists(configPath))
		{
			return (Ok: true, Message: "");
		}
		return EditHookConfig(agentKind, (string configText) => agentKind switch
		{
			AgentKind.Claude => AgentHookInstaller.RemoveClaudeHooks(configText),
			AgentKind.Codex => AgentHookInstaller.RemoveCodexHooks(configText),
			AgentKind.Antigravity => AgentHookInstaller.RemoveAntigravityBlock(configText),
			AgentKind.ZCode => AgentHookInstaller.RemoveZCodeHooks(configText),
			AgentKind.Kiki => AgentHookInstaller.RemoveKikiHooks(configText),
			_ => null,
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

	private static (bool Ok, string Message) InstallManagedBridge(AgentKind kind, int port)
	{
		string configPath = GetHookConfigPath(kind);
		string content = kind switch
		{
			AgentKind.OhMyPi => AgentHookInstaller.BuildOhMyPiBridge(port),
			AgentKind.Pi => AgentHookInstaller.BuildPiBridge(port),
			_ => AgentHookInstaller.BuildOpenCodeBridge(port),
		};
		try
		{
			bool existed = File.Exists(configPath);
			string original = existed ? File.ReadAllText(configPath) : "";
			if (existed && !AgentHookInstaller.IsManagedBridge(original, kind))
			{
				return LeftAlone();
			}
			return WriteSingleFile(kind, configPath, original, content);
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			return ConfigFailure(kind, exception);
		}
	}

	private static (bool Ok, string Message) RemoveManagedBridge(AgentKind kind)
	{
		string configPath = GetHookConfigPath(kind);
		try
		{
			if (!File.Exists(configPath))
			{
				return (Ok: true, Message: "");
			}
			string original = File.ReadAllText(configPath);
			if (!AgentHookInstaller.IsManagedBridge(original, kind))
			{
				return LeftAlone();
			}
			File.Delete(configPath);
			RefreshHookStatus();
			AppLogger.Log($"Agent hooks ({kind}): {configPath} removed");
			return (Ok: true, Message: "");
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			return ConfigFailure(kind, exception);
		}
	}

	private static (bool Ok, string Message) InstallDeepSeek(int port)
	{
		string patchPath = GetHookConfigPath(AgentKind.DeepSeekHarness);
		string bridgePath = GetDeepSeekBridgePath();
		try
		{
			bool bridgeExisted = File.Exists(bridgePath);
			string originalPatch = File.Exists(patchPath) ? File.ReadAllText(patchPath) : "";
			string originalBridge = bridgeExisted ? File.ReadAllText(bridgePath) : "";
			if (bridgeExisted && !AgentHookInstaller.IsManagedBridge(originalBridge, AgentKind.DeepSeekHarness))
			{
				return LeftAlone();
			}
			string? updatedPatch = AgentHookInstaller.AddDeepSeekPlugin(originalPatch, bridgePath, port);
			if (updatedPatch == null)
			{
				return UnsafeUpdate();
			}
			string updatedBridge = AgentHookInstaller.BuildDeepSeekBridge(port);
			if (updatedPatch == originalPatch && updatedBridge == originalBridge)
			{
				return (Ok: true, Message: "");
			}
			BackupExisting(patchPath);
			BackupExisting(bridgePath);
			CreateParentDirectory(patchPath);
			CreateParentDirectory(bridgePath);
			string bridgeTemp = bridgePath + ".glimbar-tmp";
			string patchTemp = patchPath + ".glimbar-tmp";
			bool bridgeMoved = false;
			try
			{
				File.WriteAllText(bridgeTemp, updatedBridge);
				File.WriteAllText(patchTemp, updatedPatch);
				File.Move(bridgeTemp, bridgePath, overwrite: true);
				bridgeMoved = true;
				File.Move(patchTemp, patchPath, overwrite: true);
			}
			catch
			{
				if (bridgeMoved)
				{
					RestoreFile(bridgePath, bridgeExisted, originalBridge);
				}
				throw;
			}
			finally
			{
				DeleteTemporary(bridgeTemp);
				DeleteTemporary(patchTemp);
			}
			RefreshHookStatus();
			AppLogger.Log($"Agent hooks ({AgentKind.DeepSeekHarness}): {patchPath} and {bridgePath} updated");
			return (Ok: true, Message: "");
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			return ConfigFailure(AgentKind.DeepSeekHarness, exception);
		}
	}

	private static (bool Ok, string Message) RemoveDeepSeek()
	{
		string patchPath = GetHookConfigPath(AgentKind.DeepSeekHarness);
		string bridgePath = GetDeepSeekBridgePath();
		try
		{
			bool bridgeExisted = File.Exists(bridgePath);
			string originalPatch = File.Exists(patchPath) ? File.ReadAllText(patchPath) : "";
			string originalBridge = bridgeExisted ? File.ReadAllText(bridgePath) : "";
			if (bridgeExisted && !AgentHookInstaller.IsManagedBridge(originalBridge, AgentKind.DeepSeekHarness))
			{
				return LeftAlone();
			}
			string? updatedPatch = AgentHookInstaller.RemoveDeepSeekPlugin(originalPatch);
			if (updatedPatch == null)
			{
				return UnsafeUpdate();
			}
			if (updatedPatch != originalPatch)
			{
				var written = WriteSingleFile(AgentKind.DeepSeekHarness, patchPath, originalPatch, updatedPatch);
				if (!written.Ok)
				{
					return written;
				}
			}
			if (File.Exists(bridgePath))
			{
				try
				{
					File.Delete(bridgePath);
				}
				catch (Exception exception) when (IsConfigError(exception))
				{
					AppLogger.Log($"Agent hooks ({AgentKind.DeepSeekHarness}): leftover {bridgePath}: {exception.Message}");
				}
			}
			RefreshHookStatus();
			AppLogger.Log($"Agent hooks ({AgentKind.DeepSeekHarness}): {patchPath} and {bridgePath} removed");
			return (Ok: true, Message: "");
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			return ConfigFailure(AgentKind.DeepSeekHarness, exception);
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
				return UnsafeUpdate();
			}
			return WriteSingleFile(agentKind, configPath, originalConfig, updatedConfig);
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			return ConfigFailure(agentKind, exception);
		}
	}

	private static (bool Ok, string Message) WriteSingleFile(AgentKind kind, string configPath, string original, string updated)
	{
		if (updated == original)
		{
			return (Ok: true, Message: "");
		}
		BackupExisting(configPath);
		CreateParentDirectory(configPath);
		string temporaryPath = configPath + ".glimbar-tmp";
		try
		{
			File.WriteAllText(temporaryPath, updated);
			File.Move(temporaryPath, configPath, overwrite: true);
		}
		finally
		{
			DeleteTemporary(temporaryPath);
		}
		RefreshHookStatus();
		AppLogger.Log($"Agent hooks ({kind}): {configPath} updated");
		return (Ok: true, Message: "");
	}

	private static void BackupExisting(string path)
	{
		string backupPath = path + ".glimbar-backup";
		if (File.Exists(path) && !File.Exists(backupPath))
		{
			File.Copy(path, backupPath);
		}
	}

	private static void CreateParentDirectory(string path)
	{
		string? directoryName = Path.GetDirectoryName(path);
		if (directoryName != null && directoryName.Length > 0)
		{
			Directory.CreateDirectory(directoryName);
		}
	}

	private static void DeleteTemporary(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			AppLogger.Log("Agent hooks temporary file: " + exception.Message);
		}
	}

	private static void RestoreFile(string path, bool existed, string original)
	{
		try
		{
			if (existed)
			{
				File.WriteAllText(path, original);
			}
			else if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception exception) when (IsConfigError(exception))
		{
			AppLogger.Log($"Agent hooks rollback for {path}: {exception.Message}");
		}
	}

	private static bool IsConfigError(Exception exception) => exception is IOException or UnauthorizedAccessException
		or JsonException or ArgumentException or NotSupportedException;

	private static (bool Ok, string Message) LeftAlone()
	{
		return (Ok: false, Message: "Glimbar left this file alone because it wasn't created by Glimbar.");
	}

	private static (bool Ok, string Message) UnsafeUpdate()
	{
		return (Ok: false, Message: "Glimbar couldn't safely update the hooks. Your settings file is unchanged.");
	}

	private static (bool Ok, string Message) ConfigFailure(AgentKind agentKind, Exception exception)
	{
		AppLogger.Log($"Agent hooks ({agentKind}): {exception.Message}");
		return (Ok: false, Message: (exception is JsonException) ? "Its settings file isn't valid JSON, so Glimbar left it alone." : ("Glimbar couldn't write its settings file: " + exception.Message));
	}

	private static string GetAgentSetupMessage(AgentKind agentKind)
	{
		return agentKind switch
		{
			AgentKind.Claude => "Claude Code isn't set up on this PC yet: run claude once, then connect.",
			AgentKind.Codex => "Codex isn't set up on this PC yet: run codex once, then connect.",
			AgentKind.Antigravity => "Antigravity isn't set up on this PC yet: open it once, then connect.",
			AgentKind.OhMyPi => "Oh My Pi isn't set up on this PC yet: run omp once, then connect.",
			AgentKind.DeepSeekHarness => "DeepSeek Harness isn't set up on this PC yet: run dsh once, then connect.",
			AgentKind.OpenCode => "OpenCode isn't set up on this PC yet: run opencode once, then connect.",
			AgentKind.ZCode => "ZCode isn't set up on this PC yet: open it once, then connect.",
			AgentKind.Pi => "Pi isn't set up on this PC yet: run pi once, then connect.",
			AgentKind.Kiki => "Kiki isn't set up on this PC yet: run kiki once, then connect.",
			_ => "",
		};
	}
}
