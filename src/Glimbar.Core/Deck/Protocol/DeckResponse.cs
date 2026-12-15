namespace Glimbar.Core.Deck.Protocol;

public sealed record DeckResponse
{
	public int Status { get; set; }

	public string ContentType { get; set; }

	public byte[] Body { get; set; }

	public string Cache { get; set; }

	public DeckResponse(int status, string contentType, byte[] body, string cache)
	{
		this.Status = status;
		this.ContentType = contentType;
		this.Body = body;
		this.Cache = cache;

	}

	public void Deconstruct(out int status, out string contentType, out byte[] body, out string cache)
	{
		status = Status;
		contentType = ContentType;
		body = Body;
		cache = Cache;
	}
}
