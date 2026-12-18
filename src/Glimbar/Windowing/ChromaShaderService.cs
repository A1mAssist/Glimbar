using System;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Glimbar.App;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal sealed class ChromaShaderService
{
	private (PixelShader Light, PixelShader Dark)? _shaders;
	private bool _shaderRejected;
	private bool _shaderUnavailable;

	internal event Action? PixelShaderFailed;

	internal ChromaShaderEffect? Create(ChromaFinish finish)
	{
		if (_shaderRejected || _shaderUnavailable || (RenderCapability.Tier >> 16) == 0 || !RenderCapability.IsPixelShaderVersionSupported(3, 0))
		{
			return null;
		}

		if (_shaders is null)
		{
			try
			{
				_shaders = (LoadPixelShader("chroma"), LoadPixelShader("chromablack"));
				PixelShader.InvalidPixelShaderEncountered += OnInvalidPixelShader;
			}
			catch (Exception exception)
			{
				_shaderUnavailable = true;
				AppLogger.Log($"Chroma: pixel shaders could not be loaded; Glimbar's windows keep still pictures. {exception.Message}");
				PixelShaderFailed?.Invoke();
				return null;
			}
		}

		var shaders = _shaders.Value;
		return new ChromaShaderEffect(finish.Light > 0.5f ? shaders.Light : shaders.Dark, finish);
	}

	private void OnInvalidPixelShader(object? sender, EventArgs args)
	{
		if (_shaderRejected)
		{
			return;
		}

		_shaderRejected = true;
		AppLogger.Log("Chroma: this graphics card refused the liquid's shader; Glimbar's windows keep it as a still picture.");
		PixelShaderFailed?.Invoke();
	}

	private static PixelShader LoadPixelShader(string shaderName)
	{
		string resourceName = $"Glimbar.Assets.effects.{shaderName}.ps";
		using var stream = typeof(ChromaShaderEffect).Assembly.GetManifestResourceStream(resourceName)
			?? throw new InvalidOperationException($"The shader {shaderName} is not in Glimbar.");
		var shader = new PixelShader { ShaderRenderMode = ShaderRenderMode.HardwareOnly };
		shader.SetStreamSource(stream);
		shader.Freeze();
		return shader;
	}
}
