using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using static Glimbar.Platform.Windows.CpuTemperatureProtocol;

internal static class BackgroundTask
{
	private const int InteractiveToken = 3;
	private const int CreateOrUpdate = 6, DontAddPrincipalAce = 16;
	private static readonly DirectoryInfo Folder = new(Path.GetDirectoryName(InstalledPath)!);
	private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

	internal static void Install()
	{
		dynamic service = Connect();
		dynamic definition = BuildDefinition(service);
		var acl = new DirectorySecurity();
		acl.SetSecurityDescriptorSddlForm($"O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FRFX;;;{Sid})");
		Folder.Create(acl);
		CheckFolder();
		// Only stage this running bundle. Never copy siblings from the writable install directory.
		string staged = Path.Combine(Folder.FullName, Path.GetRandomFileName());
		string? backup = File.Exists(InstalledPath) ? Path.Combine(Folder.FullName, Path.GetRandomFileName()) : null;
		try
		{
			using (var source = File.OpenRead(Environment.ProcessPath!))
			using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				source.CopyTo(output);
			var security = new FileSecurity();
			security.SetOwner(Administrators);
			new FileInfo(staged).SetAccessControl(security);
			if (backup != null) File.Move(InstalledPath, backup);
			try
			{
				File.Move(staged, InstalledPath);
				service.GetFolder(@"\").RegisterTaskDefinition(TaskName, definition, CreateOrUpdate | DontAddPrincipalAce,
					Sid, null, InteractiveToken, $"O:BAD:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGX;;;{Sid})");
			}
			catch
			{
				if (backup != null) File.Move(backup, InstalledPath, overwrite: true);
				else File.Delete(InstalledPath);
				throw;
			}
			if (backup != null) File.Delete(backup);
		}
		finally { File.Delete(staged); }
	}

	internal static dynamic BuildDefinition(dynamic service)
	{
		dynamic definition = service.NewTask(0);
		definition.RegistrationInfo.Description = "Glimbar CPU temperature (PawnIO)";
		definition.Principal.UserId = Sid;
		definition.Principal.LogonType = InteractiveToken;
		definition.Principal.RunLevel = 1;
		// Glimbar starts it on demand, including at sign-in. No independent logon or battery wakeup.
		definition.Settings.DisallowStartIfOnBatteries = false;
		definition.Settings.StopIfGoingOnBatteries = false;
		definition.Settings.ExecutionTimeLimit = "PT0S";
		definition.Settings.MultipleInstances = 3; // Stop an old instance on an immediate app restart.
		dynamic action = definition.Actions.Create(0);
		action.Path = InstalledPath;
		action.WorkingDirectory = Folder.FullName;
		action.Arguments = "--serve " + Sid;
		return definition;
	}

	internal static void Remove()
	{
		if (Folder.Exists) CheckFolder();
		dynamic root = Connect().GetFolder(@"\");
		try
		{
			dynamic task = root.GetTask(TaskName);
			if (task.Definition.Actions.Count != 1 || task.Definition.Actions[1].Path != InstalledPath)
				throw new InvalidOperationException("Unexpected task action.");
			if (task.State == 4) task.Stop(0);
			root.DeleteTask(TaskName, 0);
		}
		catch (FileNotFoundException) { }
		if (!Folder.Exists) return;
		// Task Scheduler may return before the running image is unmapped.
		for (int attempt = 0; ; attempt++)
		{
			try { File.Delete(InstalledPath); break; }
			catch (Exception error) when (attempt < 20 && error is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
		}
		if (!Folder.EnumerateFileSystemInfos().Any()) Folder.Delete();
	}

	private static void CheckFolder()
	{
		var acl = Folder.GetAccessControl();
		if (Folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || !acl.AreAccessRulesProtected ||
			!Administrators.Equals(acl.GetOwner(typeof(SecurityIdentifier))))
			throw new UnauthorizedAccessException();
		foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
		{
			if (rule.AccessControlType != AccessControlType.Allow || Administrators.Equals(rule.IdentityReference) ||
				((SecurityIdentifier)rule.IdentityReference).IsWellKnown(WellKnownSidType.LocalSystemSid)) continue;
			if ((rule.FileSystemRights & ~(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize)) != 0)
				throw new UnauthorizedAccessException();
		}
	}

	private static dynamic Connect()
	{
		dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
		service.Connect();
		return service;
	}
}
