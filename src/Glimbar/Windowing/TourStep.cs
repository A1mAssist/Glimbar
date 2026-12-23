namespace Glimbar.Windowing;

internal enum TourArtworkKind
{
	CompactIsland,
	ExpandedCard,
	Launchpad,
	TaskView,
	Shelf,
	Clipboard,
	GameStrip,
	TaskbarTray
}

internal sealed record TourStep
{
	public TourArtworkKind Artwork { get; set; }
	public string Title { get; set; }
	public string Body { get; set; }

	public TourStep(TourArtworkKind artwork, string title, string body)
	{
		this.Artwork = artwork;
		this.Title = title;
		this.Body = body;
	}

	public void Deconstruct(out TourArtworkKind artwork, out string title, out string body)
	{
		artwork = Artwork;
		title = Title;
		body = Body;
	}
}
