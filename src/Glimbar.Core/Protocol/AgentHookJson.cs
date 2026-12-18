using System;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Glimbar.Core.Protocol;

internal static class AgentHookJson
{
	internal static readonly JsonDocumentOptions Options = new JsonDocumentOptions
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
		AllowDuplicateProperties = false
	};

	internal static string Serialize(JsonObject root, string originalText)
	{
		string text = (originalText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n");
		JsonSerializerOptions options = new JsonSerializerOptions
		{
			WriteIndented = true,
			NewLine = text,
			Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
		};
		string text2 = root.ToJsonString(options);
		if (originalText.Length != 0 && !originalText.EndsWith('\n'))
		{
			return text2;
		}
		return text2 + text;
	}

	internal static bool HasComments(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		try
		{
			Utf8JsonReader utf8JsonReader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions
			{
				CommentHandling = JsonCommentHandling.Allow,
				AllowTrailingCommas = true
			});
			while (utf8JsonReader.Read())
			{
				if (utf8JsonReader.TokenType == JsonTokenType.Comment)
				{
					return true;
				}
			}
			return false;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	// JsonNode can discover malformed escapes lazily. Invalid UTF-16 is reported
	// by the string overload of Parse as a wrapped encoding exception.
	internal static bool IsInputError(Exception error) => error is JsonException or InvalidOperationException
		or ArgumentException { InnerException: EncoderFallbackException };
}
