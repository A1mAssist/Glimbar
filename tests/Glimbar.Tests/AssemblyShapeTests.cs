using System.Reflection;
using Glimbar.App;
using Glimbar.Core.Deck;
using Glimbar.Rendering;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class AssemblyShapeTests
{
	[Theory]
	[InlineData(nameof(ShaderSources.Chroma))]
	[InlineData(nameof(ShaderSources.LiquidGlass))]
	[InlineData(nameof(ShaderSources.GlassLens))]
	[InlineData(nameof(ShaderSources.LiquidMorph))]
	public void NamedShaders_CompileWithTheBundledSkiaRuntime(string name)
	{
		var source = name switch
		{
			nameof(ShaderSources.Chroma) => ShaderSources.Chroma,
			nameof(ShaderSources.LiquidGlass) => ShaderSources.LiquidGlass,
			nameof(ShaderSources.GlassLens) => ShaderSources.GlassLens,
			nameof(ShaderSources.LiquidMorph) => ShaderSources.LiquidMorph,
			_ => throw new ArgumentOutOfRangeException(nameof(name))
		};
		using var effect = SKRuntimeEffect.CreateShader(source, out var errors);
		Assert.True(effect is not null, errors);
	}

	[Fact]
	public void VideoShaders_ContainReadableDxbcBytecode()
	{
		foreach (string source in new[] { VideoShaderBytecode.VertexBase64, VideoShaderBytecode.PixelBase64 })
		{
			byte[] bytes = Convert.FromBase64String(source);
			Assert.True(bytes.AsSpan().StartsWith("DXBC"u8));
			Assert.Equal(bytes.Length, BitConverter.ToInt32(bytes, 24));
		}
	}

	[Fact]
	public void MediaLogosAndToolbarGlyphs_ParseAsPaths()
	{
		foreach (string source in new[] { IconPaths.Spotify, IconPaths.YouTube, IconPaths.Puzzle[2..], IconPaths.Gear[2..] })
		{
			using var path = SKPath.ParseSvgPathData(source);
			Assert.False(path.IsEmpty);
		}
	}

	[Fact]
	public void EntryPoint_HasStaThreadMain()
	{
		MethodInfo? main = typeof(Program).GetMethod(
			"Main",
			BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

		Assert.NotNull(main);
		Assert.Equal(typeof(int), main.ReturnType);
		Assert.NotNull(main.GetCustomAttribute<STAThreadAttribute>());
	}

	[Fact]
	public void DeckLicenseState_HasExpectedStates()
	{
		Assert.Equal(
			new[] { "None", "Checking", "Ok", "Offline", "SignIn", "Refused" },
			Enum.GetNames<DeckLicenceState>());
	}
}
