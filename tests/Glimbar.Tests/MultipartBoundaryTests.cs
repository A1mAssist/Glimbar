using System.IO;
using System.Text;
using Glimbar.Core.Clipboard;

namespace Glimbar.Tests;

public sealed class MultipartBoundaryTests
{
	private static string? Boundary(string contentType) => HttpResponseWriter.ParseRequestHead(
		$"POST /upload HTTP/1.1\r\nContent-Type: {contentType}")!.ReadMultipartBoundary();

	[Theory]
	[InlineData("multipart/form-data; boundary=\"alpha\"; charset=utf-8")]
	[InlineData("multipart/form-data; boundary=alpha")]
	[InlineData("multipart/form-data; charset=utf-8; boundary=\"alpha\"")]
	[InlineData("Multipart/Form-Data; name=\"test;boundary=unrelated\"; BOUNDARY = alpha; charset=utf-8")]
	public void ParameterOrderingAndQuotesPreserveTheSameUploadedBytes(string contentType)
	{
		var boundary = Boundary(contentType);
		Assert.NotNull(boundary);
		Assert.Equal("alpha", boundary);
		var bytes = Encoding.UTF8.GetBytes("多行\r\nwith \0 and a trailing space ");
		using var body = new MemoryStream();
		body.Write("--alpha\r\nContent-Disposition: form-data; name=\"files\"; filename=\"a.txt\"\r\n\r\n"u8);
		body.Write(bytes);
		body.Write("\r\n--alpha--\r\n"u8);
		body.Position = 0;
		using var output = new MemoryStream();
		var saved = MultipartFormDataParser.SaveFileParts(body, boundary, _ => output, bytes.Length);
		Assert.Equal("a.txt", Assert.Single(saved));
		Assert.Equal(bytes, output.ToArray());
	}

	[Theory]
	[InlineData("multipart/form-data; boundary=\"\"")]
	[InlineData("multipart/form-data; boundary=\"broken")]
	[InlineData("multipart/form-data; x-boundary=other")]
	[InlineData("multipart/form-data-extra; boundary=other")]
	[InlineData("text/plain; boundary=other")]
	public void InvalidFormsDoNotSupplyABoundary(string contentType) => Assert.Null(Boundary(contentType));

	[Fact]
	public void BoundaryLimitAppliesToTheUnquotedToken()
	{
		var limit = new string('x', 70);
		Assert.Equal(limit, Boundary($"multipart/form-data; boundary=\"{limit}\"; charset=utf-8"));
		Assert.Null(Boundary($"multipart/form-data; boundary=\"{limit}x\"; charset=utf-8"));
	}
}
