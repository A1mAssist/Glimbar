namespace Glimbar.Core.Deck.Protocol;

public sealed record DeckRequest
{
	public string Method { get; set; }

	public string Path { get; set; }

	public string Host { get; set; }

	public string ContentType { get; set; }

	public string Authorization { get; set; }

	public byte[] Body { get; set; }

	public string Address { get; set; }

	public string UserAgent { get; set; }

	public DeckRequest(string method, string path, string host, string contentType, string authorization, byte[] body, string address, string userAgent)
	{
		this.Method = method;
		this.Path = path;
		this.Host = host;
		this.ContentType = contentType;
		this.Authorization = authorization;
		this.Body = body;
		this.Address = address;
		this.UserAgent = userAgent;

	}

	public void Deconstruct(out string method, out string path, out string host, out string contentType, out string authorization, out byte[] body, out string address, out string userAgent)
	{
		method = Method;
		path = Path;
		host = Host;
		contentType = ContentType;
		authorization = Authorization;
		body = Body;
		address = Address;
		userAgent = UserAgent;
	}
}
