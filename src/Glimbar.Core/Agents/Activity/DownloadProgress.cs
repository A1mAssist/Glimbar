namespace Glimbar.Core.Agents.Activity;

public record struct DownloadProgress(string Name, long Bytes, double BytesPerSecond, bool JustStarted = false)
{
	public bool IsStalled
	{
		get
		{
			if (BytesPerSecond <= 0.0)
			{
				return !JustStarted;
			}
			return false;
		}
	}
}
