namespace Glimbar.Rendering;

public sealed record ChromaFinish
{
	public string Key { get; set; }

	public float Light { get; set; }

	public float Hold { get; set; }

	public static readonly ChromaFinish Chroma = new ChromaFinish("chroma", 1f, 1.15f);

	public static readonly ChromaFinish ChromaBlack = new ChromaFinish("chromablack", 0f, 2.6f);

	public ChromaFinish(string key, float light, float hold)
	{
		this.Key = key;
		this.Light = light;
		this.Hold = hold;
	}

	public ChromaFinish WithExtendedHold()
	{
		ChromaFinish chromaFinish = this with { };
		chromaFinish.Hold = 6f;
		return chromaFinish;
	}

	public static ChromaFinish? FromThemeName(string themeName)
	{
		if (!(themeName == "chroma"))
		{
			if (themeName == "chromablack")
			{
				return ChromaBlack;
			}
			return null;
		}
		return Chroma;
	}

	public void Deconstruct(out string key, out float light, out float hold)
	{
		key = Key;
		light = Light;
		hold = Hold;
	}
}
