using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Services.Integrations;

internal sealed record StoredClipboardEntry(string Text, DateTimeOffset timestamp, bool Pinned, string? ImagePath = null, int Width = 0, int Height = 0, List<string>? Files = null, List<string>? Folders = null)
{
	public string Text { get; set; } = Text;

	public DateTimeOffset At { get; set; } = timestamp;

	public bool Pinned { get; set; } = Pinned;

	public string? ImagePath { get; set; } = ImagePath;

	public int Width { get; set; } = Width;

	public int Height { get; set; } = Height;

	public List<string>? Files { get; set; } = Files;

	public List<string>? Folders { get; set; } = Folders;

	public override string ToString()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("Stored");
		stringBuilder.Append(" { ");
		if (PrintMembers(stringBuilder))
		{
			stringBuilder.Append(' ');
		}
		stringBuilder.Append('}');
		return stringBuilder.ToString();
	}

	private bool PrintMembers(StringBuilder builder)
	{
		RuntimeHelpers.EnsureSufficientExecutionStack();
		builder.Append("Text = ");
		builder.Append((object?)Text);
		builder.Append(", At = ");
		builder.Append(At.ToString());
		builder.Append(", Pinned = ");
		builder.Append(Pinned.ToString());
		builder.Append(", ImagePath = ");
		builder.Append((object?)ImagePath);
		builder.Append(", Width = ");
		builder.Append(Width.ToString());
		builder.Append(", Height = ");
		builder.Append(Height.ToString());
		builder.Append(", Files = ");
		builder.Append(Files);
		builder.Append(", Folders = ");
		builder.Append(Folders);
		return true;
	}
}

internal sealed class ClipboardHistoryPersistence : IDisposable
{
	private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1L);

	private readonly string _storageDirectory;

	private readonly Timer _saveTimer;

	private readonly object _saveLock = new object();

	private IReadOnlyList<StoredClipboardEntry>? _pendingSave;

	public ClipboardHistoryPersistence(string storageDirectory)
	{
		_storageDirectory = storageDirectory;
		_saveTimer = new Timer(delegate
		{
			Save();
		}, null, -1, -1);
	}

	private string GetHistoryFilePath() => Path.Combine(_storageDirectory, "clipboard.dat");

	public List<StoredClipboardEntry>? Load()
	{
		if (!File.Exists(GetHistoryFilePath()))
		{
			return null;
		}
		string text = DpapiStringProtector.Unprotect(File.ReadAllText(GetHistoryFilePath()));
		if (text.Length == 0)
		{
			return null;
		}
		return JsonSerializer.Deserialize<List<StoredClipboardEntry>>(text) ?? new List<StoredClipboardEntry>();
	}

	public void ScheduleSave(IReadOnlyList<StoredClipboardEntry> pending)
	{
		Interlocked.Exchange(ref _pendingSave, pending);
		_saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
	}

	public void Save()
	{
		lock (_saveLock)
		{
			var readOnlyList = Interlocked.Exchange(ref _pendingSave, null);
			if (readOnlyList == null) return;
			try
			{
				if (readOnlyList.Count == 0)
				{
					if (File.Exists(GetHistoryFilePath()))
					{
						File.Delete(GetHistoryFilePath());
					}
				}
				else
				{
					string text = GetHistoryFilePath() + ".tmp";
					File.WriteAllText(text, DpapiStringProtector.Protect(JsonSerializer.Serialize(readOnlyList)));
					File.Move(text, GetHistoryFilePath(), overwrite: true);
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Clipboard not saved: " + exception.Message);
			}
		}
	}

	public void Dispose()
	{
		_saveTimer.Dispose();
		Save();
	}
}
