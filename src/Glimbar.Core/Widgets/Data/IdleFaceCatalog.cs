using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class IdleFaceCatalog
{
	public const double AnimationDelaySeconds = 2.0;
	public const string EmptyFaceKey = "empty";
	public const string CatPetKey = "cat";

	public static readonly IReadOnlyList<(IdleFaceKind Kind, string Key)> FaceKeys = Array.AsReadOnly<(IdleFaceKind, string)>(
	[
		(IdleFaceKind.Empty, EmptyFaceKey),
		(IdleFaceKind.Time, "time"),
		(IdleFaceKind.Date, "date"),
		(IdleFaceKind.Weather, "weather"),
		(IdleFaceKind.TimeWeather, "timeweather"),
		(IdleFaceKind.Battery, "battery"),
		(IdleFaceKind.Computer, "computer"),
		(IdleFaceKind.NextEvent, "event"),
		(IdleFaceKind.Pet, "pet")
	]);

	public static readonly IReadOnlyList<(PetKind Kind, string Key)> PetKeys = Array.AsReadOnly<(PetKind, string)>(
	[
		(PetKind.Cat, CatPetKey),
		(PetKind.Dog, "dog"),
		(PetKind.Bunny, "bunny"),
		(PetKind.Fox, "fox"),
		(PetKind.Panda, "panda")
	]);

	public static IdleFaceKind ParseFaceKind(string? key)
	{
		string? normalized = key?.Trim().ToLowerInvariant();
		for (int i = 0; i < FaceKeys.Count; i++)
		{
			var (kind, faceKey) = FaceKeys[i];
			if (faceKey == normalized)
			{
				return kind;
			}
		}
		return IdleFaceKind.Empty;
	}

	public static string FormatFaceKind(IdleFaceKind kind) => FaceKeys.First(face => face.Kind == kind).Key;

	public static PetKind ParsePetKind(string? key)
	{
		string? normalized = key?.Trim().ToLowerInvariant();
		for (int i = 0; i < PetKeys.Count; i++)
		{
			var (kind, petKey) = PetKeys[i];
			if (petKey == normalized)
			{
				return kind;
			}
		}
		return PetKind.Cat;
	}

	public static string FormatPetKind(PetKind kind) => PetKeys.First(pet => pet.Kind == kind).Key;

	public static float GetMinWidth(IdleFaceKind kind, float width) => Math.Max(width, kind switch
	{
		IdleFaceKind.TimeWeather => 176f,
		IdleFaceKind.Computer or IdleFaceKind.Pet => 172f,
		IdleFaceKind.NextEvent => 236f,
		_ => width
	});

	public static bool ShouldAnimate(IdleFaceKind kind, bool hasContent, bool reducedMotion, double elapsedSeconds) =>
		kind != IdleFaceKind.Empty && hasContent && !reducedMotion && elapsedSeconds >= AnimationDelaySeconds;

	public static bool IsWeatherFace(IdleFaceKind kind) => kind is IdleFaceKind.Weather or IdleFaceKind.TimeWeather;

	public static bool IsComputerFace(IdleFaceKind kind) => kind == IdleFaceKind.Computer;
}
