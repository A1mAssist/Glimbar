using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class ChromaShaderEffectTests
{
	[Fact]
	public void LaterUniformsDoNotChangeAnAlreadyBuiltShader()
	{
		var clock = IslandClock.TimeOverrideSeconds;
		try
		{
			static byte[] Pixels(SKShader shader)
			{
				using var bitmap = new SKBitmap(100, 48);
				using var canvas = new SKCanvas(bitmap);
				using var paint = new SKPaint { Shader = shader };
				canvas.Clear(SKColors.Transparent);
				canvas.DrawPaint(paint);
				return bitmap.Bytes;
			}
			IslandClock.TimeOverrideSeconds = 20;
			using var first = ChromaShader.CreateShader(ChromaFinish.Chroma, SKRect.Create(100, 48), 17, 1)!;
			Assert.NotNull(first);
			var reference = Pixels(first);
			IslandClock.TimeOverrideSeconds = 37;
			using var other = ChromaShader.CreateShader(ChromaFinish.ChromaBlack, SKRect.Create(56, 28), 6, 2,
				5, 7, IslandSide.Right, 3, ChromaPart.Edge)!;
			Assert.NotNull(other);
			Assert.False(reference.AsSpan().SequenceEqual(Pixels(other)));
			Assert.Equal(reference, Pixels(first));
			IslandClock.TimeOverrideSeconds = 20;
			using var restored = ChromaShader.CreateShader(ChromaFinish.Chroma, SKRect.Create(100, 48), 17, 1)!;
			Assert.Equal(reference, Pixels(restored));
		}
		finally { IslandClock.TimeOverrideSeconds = clock; }
	}

	[Theory]
	[InlineData(28, 24)]
	[InlineData(181, 83)]
	public void ChromaSurfaceFillsTheCenterButRimLeavesItClear(int width, int height)
	{
		var bounds = SKRect.Create(width, height);
		var finish = ChromaFinish.Chroma;
		byte[] rim = Assert.IsType<byte[]>(ChromaShader.RenderRimPixels(finish, bounds, width, height, 8, 1));
		byte[] surface = Assert.IsType<byte[]>(ChromaShader.RenderSurfacePixels(finish, bounds, width, height, 8, 1));
		Assert.Equal(width * height * 4, surface.Length);
		Assert.Equal(surface.Length, rim.Length);
		int centerAlpha = ((height / 2) * width + width / 2) * 4 + 3;
		Assert.Equal(0, rim[centerAlpha]);
		Assert.True(surface[centerAlpha] > 0);
		Assert.True(rim.AsSpan().ContainsAnyExcept((byte)0));
	}

	[Fact]
	public void PublicShaderProperties_MatchTheirWpfNamesAndPixelShaderRegisters()
	{
		Assert.Equal("Input", ChromaShaderEffect.InputProperty.Name);
		Assert.Equal(typeof(Brush), ChromaShaderEffect.InputProperty.PropertyType);
		Assert.Equal(typeof(ChromaShaderEffect), ChromaShaderEffect.InputProperty.OwnerType);
		Assert.IsAssignableFrom<Brush>(ChromaShaderEffect.InputProperty.GetMetadata(typeof(ChromaShaderEffect)).DefaultValue);
		AssertProperty(ChromaShaderEffect.CardProperty, "Card", typeof(Point4D), new Point4D(0, 0, 1, 1));
		AssertProperty(ChromaShaderEffect.RadiusProperty, "Radius", typeof(double), 0.0);
		AssertProperty(ChromaShaderEffect.RimProperty, "Rim", typeof(double), 1.0);
		AssertProperty(ChromaShaderEffect.ScaleProperty, "Scale", typeof(double), 1.0);
		AssertProperty(ChromaShaderEffect.TimeProperty, "Time", typeof(double), 20.0);
		AssertProperty(ChromaShaderEffect.HoldProperty, "Hold", typeof(double), 1.0);
	}

	[Theory]
	[InlineData("chroma")]
	[InlineData("chromablack")]
	public void CompiledShaderResources_AreEmbeddedAndReadable(string shaderName)
	{
		string resourceName = $"Glimbar.Assets.effects.{shaderName}.ps";
		using Stream stream = typeof(ChromaShaderEffect).Assembly.GetManifestResourceStream(resourceName)
			?? throw new InvalidOperationException($"Embedded pixel shader is missing: {resourceName}.");

		Assert.True(stream.Length > 0);
		Assert.True(stream.CanRead);
	}

	private static void AssertProperty(
		DependencyProperty property,
		string expectedName,
		Type expectedType,
		object? expectedDefault)
	{
		Assert.Equal(expectedName, property.Name);
		Assert.Equal(expectedType, property.PropertyType);
		Assert.Equal(typeof(ChromaShaderEffect), property.OwnerType);
		Assert.Equal(expectedDefault, property.GetMetadata(typeof(ChromaShaderEffect)).DefaultValue);
	}
}
