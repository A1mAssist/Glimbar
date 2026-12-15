using System.IO;
using System.Text.Json;
using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TilePayloadTests
{
	[Theory]
	[InlineData("good", TileState.Good)]
	[InlineData("pass", TileState.Good)]
	[InlineData("passing", TileState.Good)]
	[InlineData("green", TileState.Good)]
	[InlineData("ok", TileState.Good)]
	[InlineData("warn", TileState.Warn)]
	[InlineData("warning", TileState.Warn)]
	[InlineData("yellow", TileState.Warn)]
	[InlineData("amber", TileState.Warn)]
	[InlineData("bad", TileState.Bad)]
	[InlineData("fail", TileState.Bad)]
	[InlineData("failing", TileState.Bad)]
	[InlineData("error", TileState.Bad)]
	[InlineData("red", TileState.Bad)]
	[InlineData("failed", TileState.Neutral)]
	[InlineData("", TileState.Neutral)]
	public void StateAliasesIgnoreCaseAndSurroundingSpace(string state, TileState expected)
	{
		var payload = TilePayload.FromFields(new Dictionary<string, string>
		{
			["id"] = "ci",
			["title"] = "Build",
			["state"] = $"  {state.ToUpperInvariant()}  "
		});
		Assert.Equal(expected, Assert.IsType<TilePayload>(payload).State);
	}

	[Fact]
	public void JsonAndQueryFieldsProduceTheSameNormalizedTile()
	{
		var json = TilePayload.FromJson("""
			{"id":" CI_Main-V1.2 ","value":42,"detail":" A\r\nB ","progress":75,"ttl":90000,"notify":true,"state":"Warn"}
			""");
		var fields = TilePayload.FromFields(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["ID"] = "ci_main-v1.2",
			["value"] = "42",
			["detail"] = "A  B",
			["progress"] = "0.75",
			["ttl"] = "86400",
			["notify"] = "YES",
			["state"] = "amber"
		});
		var expected = new TilePayload("ci_main-v1.2", "ci_main-v1.2", "42", "A  B", 0.75f, TileState.Warn, 86400, true, false);
		Assert.Equal(expected, json);
		Assert.Equal(expected, fields);
	}

	[Theory]
	[InlineData("{")]
	[InlineData("[]")]
	[InlineData("""{"id":null,"title":"Build"}""")]
	[InlineData("""{"id":"a/b","remove":true}""")]
	[InlineData("""{"id":"ci","detail":"only detail"}""")]
	[InlineData("""{"id":"ci","remove":" yes "}""")]
	public void RejectsMalformedOrIncompletePayloads(string json) => Assert.Null(TilePayload.FromJson(json));

	[Fact]
	public void TextBudgetsDoNotSplitSurrogatesCombiningMarksOrEmojiSequences()
	{
		foreach (var element in new[] { "😀", "e\u0301", "👩‍💻", "🇨🇳" })
		{
			string title = new('汉', TilePayload.MaximumTitleLength - 1);
			string value = new('字', TilePayload.MaximumValueLength - 1);
			string detail = new('好', TilePayload.MaximumDetailLength - 1);
			var payload = TilePayload.FromJson(JsonSerializer.Serialize(new
			{
				id = "ci", title = title + element, value = value + element, detail = detail + element
			}));
			Assert.NotNull(payload);
			Assert.Equal((title, value, detail), (payload.Title, payload.Value, payload.Detail));
			Assert.Equal(payload, JsonSerializer.Deserialize<TilePayload>(JsonSerializer.Serialize(payload)));
			string fits = title[..(TilePayload.MaximumTitleLength - element.Length)] + element;
			Assert.Equal(fits, TilePayload.FromFields(new Dictionary<string, string> { ["id"] = "ci", ["title"] = fits + "!" })?.Title);
		}
	}

	[Fact]
	public void WideTileValuesStayInTheirColumnDuringAndAfterAnUpdate()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var bitmap = new SKBitmap(760, 360);
		using var canvas = new SKCanvas(bitmap);
		canvas.Scale(2);
		var now = DateTimeOffset.UnixEpoch;
		var board = TileBoard.Empty;
		foreach (string json in new[]
		{
			"""{"id":"build","title":"构建进度","value":"75%","detail":"正在生成安装包","progress":75}""",
			"""{"id":"test","title":"测试结果","value":"测试完成全部通过正在整理本次回归结果","state":"good","detail":"本次回归已完成 ✅"}""",
			"""{"id":"locale","title":"多语言检查","value":"é · 中文","detail":"组合字符与表情 👩‍💻"}""",
			"""{"id":"queue","title":"任务队列","value":"3","detail":"等待提交"}"""
		}) board = board.Upsert(Assert.IsType<TilePayload>(TilePayload.FromJson(json)), now);
		for (int frame = 0; frame < 3; frame++)
		{
			canvas.Clear(SKColors.Black);
			renderer.ReduceMotion = frame == 2;
			if (frame > 0) board = board.Upsert(Assert.IsType<TilePayload>(TilePayload.FromJson(
				frame == 1 ? """{"id":"test","title":"测试结果","value":"成功"}""" : """{"id":"test","title":"测试结果","value":"通过"}""")), now);
			renderer.DrawTilesPanel(canvas, SKRect.Create(380, 180), 1, new PanelContent { Tiles = board.Tiles });
			if (frame == 0 && Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } directory)
			{
				Directory.CreateDirectory(directory);
				using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(Path.Combine(directory, "tiles.png"), data.ToArray());
			}
			for (int y = 60; y < 126; y++)
				Assert.Equal(SKColors.Black, bitmap.GetPixel(380, y));
		}
	}

	[Fact]
	public void RemovalNeedsOnlyAnIdAndKeepsDefaultValues()
	{
		var payload = TilePayload.FromJson("""{"id":"CI","remove":1,"progress":"NaN","ttl":"invalid"}""");
		Assert.Equal(new TilePayload("ci", "ci", "", "", null, TileState.Neutral, 600, false, true), payload);
	}

	[Fact]
	public void IdIsTruncatedBeforeValidationAndTextAndNumbersRespectTheirBounds()
	{
		string text = new('x', 64);
		var payload = TilePayload.FromFields(new Dictionary<string, string>
		{
			["id"] = text[..32] + "/",
			["title"] = text,
			["value"] = text,
			["detail"] = text,
			["progress"] = "-1",
			["ttl"] = "0"
		});
		Assert.Equal(new TilePayload(text[..32], text[..24], text[..18], text[..60], 0f, TileState.Neutral, 1, false, false), payload);
	}
}
