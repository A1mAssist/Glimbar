using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using Glimbar.App;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class ChromaShaderEffect : ShaderEffect
{
	// Both compiled shaders use sampler s0 and the same constant registers c0 through c5.
	public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(ChromaShaderEffect), 0);
	public static readonly DependencyProperty CardProperty = RegisterConstant("Card", new Point4D(0, 0, 1, 1), 0);
	public static readonly DependencyProperty RadiusProperty = RegisterConstant("Radius", 0.0, 1);
	public static readonly DependencyProperty RimProperty = RegisterConstant("Rim", 1.0, 2);
	public static readonly DependencyProperty ScaleProperty = RegisterConstant("Scale", 1.0, 3);
	public static readonly DependencyProperty TimeProperty = RegisterConstant(nameof(Time), 20.0, 4);
	public static readonly DependencyProperty HoldProperty = RegisterConstant("Hold", 1.0, 5);

	private static (PixelShader Light, PixelShader Dark)? _shaders;
	private static bool _shaderRejected;
	private static bool _shaderUnavailable;

	public static event Action? PixelShaderFailed;

	public double Time
	{
		get => (double)GetValue(TimeProperty);
		set => SetValue(TimeProperty, value);
	}

	private static DependencyProperty RegisterConstant<T>(string name, T defaultValue, int register) where T : struct =>
		DependencyProperty.Register(name, typeof(T), typeof(ChromaShaderEffect),
			new UIPropertyMetadata(defaultValue, PixelShaderConstantCallback(register)));

	private ChromaShaderEffect(PixelShader shader, ChromaFinish finish)
	{
		PixelShader = shader;
		SetValue(HoldProperty, (double)finish.Hold);
		UpdateShaderValue(InputProperty);
		UpdateShaderValue(CardProperty);
		UpdateShaderValue(RadiusProperty);
		UpdateShaderValue(RimProperty);
		UpdateShaderValue(ScaleProperty);
		UpdateShaderValue(TimeProperty);
		UpdateShaderValue(HoldProperty);
	}

	public static ChromaShaderEffect? Create(ChromaFinish finish)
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

	private static void OnInvalidPixelShader(object? sender, EventArgs args)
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

	public void UpdateShaderParameters(double width, double height, double radius, double scale)
	{
		var bounds = new SKRect(0, 0, (float)width, (float)height);
		SetValue(CardProperty, new Point4D(0, 0, width, height));
		SetValue(RadiusProperty, radius);
		SetValue(RimProperty, (double)ChromaShader.GetRimWidth(bounds, (float)scale));
		SetValue(ScaleProperty, scale);
	}
}
