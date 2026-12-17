using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Glimbar.Core.Widgets.Data;

public sealed record PetColorPalette(string Key, string Label, int? Coat = null, int? Mark = null, int? Accent = null);

public static class PetCatalog
{
	public const int MaxNameLength = 16;

	public static readonly IReadOnlyList<PetColorPalette> ColorOptions = Array.AsReadOnly(
	[
		new PetColorPalette("classic", "Classic"),
		new PetColorPalette("ginger", "Ginger", 0xE8914A, 0xFFDFC0, 0x4A2715),
		new PetColorPalette("cream", "Cream", 0xF3E1C2, 0xFFF8EC, 0x594536),
		new PetColorPalette("mint", "Mint", 0x76C7A4, 0xD8F5E5, 0x174C3C),
		new PetColorPalette("sky", "Sky", 0x70B8F2, 0xD9EEFF, 0x1C3F66),
		new PetColorPalette("rose", "Rose", 0xF28CA8, 0xFFD8E2, 0x6B233B),
		new PetColorPalette("lavender", "Lavender", 0xB79AF2, 0xEBDFFF, 0x3D2866)
	]);

	private static readonly IReadOnlyDictionary<PetKind, PetDefinition> Definitions =
		new Dictionary<PetKind, PetDefinition>
		{
			[PetKind.Cat] = Build(PetKind.Cat, "cat", "Cat",
				Cat.Sit, Cat.Blink, Cat.StepA, Cat.StepB, Cat.Sleep, Cat.Stretch,
				walk: [
					new PetFrame(Cat.StepA, 0.14f),
					new PetFrame(Cat.StepB, 0.14f, OffsetY: 1f),
					new PetFrame(Cat.StepA, 0.14f),
					new PetFrame(Cat.StepB, 0.14f, OffsetY: 1f)
				]),
			[PetKind.Dog] = Build(PetKind.Dog, "dog", "Dog",
				Dog.Sit, Dog.Blink, Dog.StepA, Dog.StepB, Dog.Sleep, Dog.Stretch),
			[PetKind.Bunny] = Build(PetKind.Bunny, "bunny", "Bunny",
				Bunny.Sit, Bunny.Blink, Bunny.StepA, Bunny.StepB, Bunny.Sleep, Bunny.Stretch,
				walk: [
					new PetFrame(Bunny.StepA, 0.115f),
					new PetFrame(Bunny.StepB, 0.115f, OffsetY: 1f),
					new PetFrame(Bunny.StepB, 0.105f, OffsetY: 2f),
					new PetFrame(Bunny.StepB, 0.115f, OffsetY: 1f)
				]),
			[PetKind.Fox] = Build(PetKind.Fox, "fox", "Fox",
				Fox.Sit, Fox.Blink, Fox.StepA, Fox.StepB, Fox.Sleep, Fox.Stretch, walkSpeed: 0.155f),
			[PetKind.Panda] = Build(PetKind.Panda, "panda", "Panda",
				Panda.Sit, Panda.Blink, Panda.StepA, Panda.StepB, Panda.Sleep, Panda.Stretch, walkSpeed: 0.11f,
				walk: [
					new PetFrame(Panda.StepA, 0.14f),
					new PetFrame(Panda.StepB, 0.15f, OffsetY: 1f),
					new PetFrame(Panda.Sit, 0.14f),
					new PetFrame(Panda.StepB, 0.15f, OffsetY: 1f)
				])
		};

	public static PetDefinition Get(PetKind kind) =>
		Definitions.TryGetValue(kind, out PetDefinition? definition) ? definition : Definitions[PetKind.Cat];

	public static PetColorPalette GetColor(string? key)
	{
		string normalized = NormalizeColorKey(key);
		for (int index = 0; index < ColorOptions.Count; index++)
			if (ColorOptions[index].Key == normalized)
				return ColorOptions[index];
		return ColorOptions[0];
	}

	public static string NormalizeColorKey(string? key)
	{
		string normalized = key?.Trim().ToLowerInvariant() ?? "";
		for (int index = 0; index < ColorOptions.Count; index++)
			if (ColorOptions[index].Key == normalized)
				return normalized;
		return ColorOptions[0].Key;
	}

	public static string NormalizeName(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return "";
		var builder = new StringBuilder();
		bool pendingSpace = false;
		foreach (char character in name.Trim())
		{
			if (char.IsWhiteSpace(character))
			{
				pendingSpace = builder.Length > 0;
				continue;
			}
			if (pendingSpace)
			{
				builder.Append(' ');
				pendingSpace = false;
			}
			builder.Append(character);
		}
		string compact = builder.ToString();
		if (compact.Length <= MaxNameLength)
			return compact;
		StringInfo info = new(compact);
		if (info.LengthInTextElements <= MaxNameLength)
			return compact;
		return info.SubstringByTextElements(0, MaxNameLength).TrimEnd();
	}

	private static PetDefinition Build(
		PetKind kind,
		string key,
		string displayName,
		string[] sit,
		string[] blink,
		string[] stepA,
		string[] stepB,
		string[] sleep,
		string[] stretch,
		float walkSpeed = 0.128f,
		PetFrame[]? walk = null)
	{
		walk ??=
		[
			new PetFrame(stepA, 0.125f),
			new PetFrame(stepB, 0.125f)
		];
		var clips = new Dictionary<PetClip, PetAnimationClip>
		{
			[PetClip.Sit] = new(PetClip.Sit, true,
			[
				new PetFrame(sit, 2.6f),
				new PetFrame(sit, 0.24f, OffsetX: 0.04f),
				new PetFrame(blink, 0.14f),
				new PetFrame(sit, 0.42f)
			]),
			[PetClip.Walk] = new(PetClip.Walk, true, walk),
			[PetClip.Look] = new(PetClip.Look, true,
			[
				new PetFrame(sit, 1.25f),
				new PetFrame(sit, 0.2f, OffsetY: 0.5f),
				new PetFrame(blink, 0.14f),
				new PetFrame(sit, 0.5f)
			]),
			[PetClip.Sleep] = new(PetClip.Sleep, true, [new PetFrame(sleep, 1.2f)]),
			[PetClip.Poke] = new(PetClip.Poke, false,
			[
				new PetFrame(sit, 0.09f),
				new PetFrame(sit, 0.11f, OffsetY: 1f),
				new PetFrame(blink, 0.12f, OffsetY: 2f),
				new PetFrame(sit, 0.12f, OffsetY: 1f)
			]),
			[PetClip.Happy] = new(PetClip.Happy, false,
			[
				new PetFrame(stepA, 0.11f, OffsetY: 1f),
				new PetFrame(stepB, 0.12f, OffsetY: 2f),
				new PetFrame(sit, 0.13f, OffsetY: 1f),
				new PetFrame(blink, 0.18f, OffsetY: 0.5f)
			]),
			[PetClip.Stretch] = new(PetClip.Stretch, false,
			[
				new PetFrame(stretch, 0.42f, OffsetY: 0.5f),
				new PetFrame(sit, 0.18f)
			]),
			[PetClip.Alert] = new(PetClip.Alert, false,
			[
				new PetFrame(sit, 0.12f, OffsetY: 1f),
				new PetFrame(blink, 0.18f, OffsetY: 1.5f),
				new PetFrame(sit, 0.3f)
			])
		};
		return new PetDefinition(kind, key, displayName, clips, walkSpeed);
	}

	private static string[] Rows(params string[][] frames) => frames[0];

	private static class Cat
	{
		public static readonly string[] Sit = Rows(
			[".......#....#...", ".......##..##...", ".......######...", "......########..", "..##..#####o##..", "...#...######...", "...#...###++....", "..#...####++....", "..#..######+....", "..#..#######....", "...#.#######....", "...##########..."]);
		public static readonly string[] Blink = Rows(
			[".......#....#...", ".......##..##...", ".......######...", "......########..", "..##..########..", "...#...######...", "...#...###++....", "..#...####++....", "..#..######+....", "..#..#######....", "...#.#######....", "...##########..."]);
		public static readonly string[] StepA = Rows(
			[".......#....#...", ".......##..##...", ".......######...", "......########..", "..##..#####o##..", "...#...######...", "...#...###++....", "..#...####++....", "..#..######+....", "..#..#######....", "...#.#######....", "...##########..."]);
		public static readonly string[] StepB = Rows(
			[".......#....#...", ".......##..##...", ".......######...", "......########..", ".##...#####o##..", "..#....######...", "..#....###++....", ".#....####++....", ".#...######+....", ".#...#######....", "..#..#######....", "...##########..."]);
		public static readonly string[] Sleep = Rows(
			["................", "................", "................", "................", "...........#..#.", "...........#++..", "..........#####.", "...##########+#.", ".############++.", ".+#########+###.", ".+++++########..", "..+............."]);
		public static readonly string[] Stretch = Rows(
			[".......#....#...", ".......##..##...", ".......######...", "......########..", ".##...#####o##..", "..#....######...", "..#....###++....", ".#....####++....", ".#...######+....", ".#...#######....", "..#..#######....", "...##########..."]);
	}

	private static class Dog
	{
		public static readonly string[] Sit = Rows(
			["................", ".#.......###....", ".#.....++####...", ".##....++#.##...", "..##...++#####o.", "...#...++###++#.", "...##########+..", "..#####ooo##....", "..##########....", "..##########....", "..#########.....", "..###....###...."]);
		public static readonly string[] Blink = Rows(
			["................", ".#.......###....", ".#.....++####...", ".##....++####...", "..##...++#####o.", "...#...++###++#.", "...##########+..", "..#####ooo##....", "..##########....", "..##########....", "..#########.....", "..###....###...."]);
		public static readonly string[] StepA = Rows(
			["................", ".#.......###....", ".#.....++####...", ".##....++#.##...", "..##...++#####o.", "...#...++###++#.", "...##########+..", "..#####ooo##....", "..##########....", "..##########....", "..#########.....", "..###....###...."]);
		public static readonly string[] StepB = Rows(
			["................", ".#.......###....", ".#.....++####...", ".##....++#.##...", "..##...++#####o.", "...#...++###++#.", "...##########+..", "..#####ooo##....", "..##########....", "..##########....", ".#########......", ".###.....####..."]);
		public static readonly string[] Sleep = Rows(
			["................", "................", "................", "................", "................", "...........###..", ".........++####.", "...######++##++.", ".#+######++###+.", ".########ooo###.", ".##ooo########..", "................"]);
		public static readonly string[] Stretch = Rows(
			["................", ".#.......###....", ".#.....++####...", ".##....++#.##...", "..##...++#####o.", "...#...++###++#.", "...##########+..", "..#####ooo##....", "..##########....", "..##########....", ".#########......", ".###.....####..."]);
	}

	private static class Bunny
	{
		public static readonly string[] Sit = Rows(
			["..........##....", ".....##..#+#....", ".....#+#.#+#....", "......##.#+#....", ".......######...", ".......####o##..", "......######+o..", "....######++....", ".++.######+++...", ".+########+++...", "...######..##...", "....####++.##..."]);
		public static readonly string[] Blink = Rows(
			["..........##....", ".....##..#+#....", ".....#+#.#+#....", "......##.#+#....", ".......######...", ".......#######..", "......######+o..", "....######++....", ".++.######+++...", ".+########+++...", "...######..##...", "....####++.##..."]);
		public static readonly string[] StepA = Rows(
			["..........##....", ".....##..#+#....", ".....#+#.#+#....", "......##.#+#....", ".......######...", ".......####o##..", "......######+o..", "....######++....", ".++.######+++...", ".+########+++...", "...######..##...", "....####++.##..."]);
		public static readonly string[] StepB = Rows(
			["..........##....", ".....##..#+#....", ".....#+#.#+#....", "......##.#+#....", ".......######...", ".......####o##..", "......######+o..", "....######++....", ".++.######+++...", ".+########+++...", "..#######...##..", "...#####++...##."]);
		public static readonly string[] Sleep = Rows(
			["................", "................", "....#...........", "....##..........", "....++##...###..", "......++#######.", "........+######.", ".++##########+#.", ".++#########+##.", ".++############.", ".##########+++..", "..###########..."]);
		public static readonly string[] Stretch = Rows(
			["..........##....", ".....##..#+#....", ".....#+#.#+#....", "......##.#+#....", ".......######...", ".......####o##..", "......######+o..", "....######++....", ".++.######+++...", ".+########+++...", "..#######...##..", "...#####++...##."]);
	}

	private static class Fox
	{
		public static readonly string[] Sit = Rows(
			["................", ".+......#..#....", ".++.....##.##...", ".++##...#####...", "..####..###o##..", "..####..######o.", "...###...##++...", "....######++....", ".....#######....", ".....#######....", ".....##...##....", ".....oo...oo...."]);
		public static readonly string[] Blink = Rows(
			["................", ".+......#..#....", ".++.....##.##...", ".++##...#####...", "..####..######..", "..####..######o.", "...###...##++...", "....######++....", ".....#######....", ".....#######....", ".....##...##....", ".....oo...oo...."]);
		public static readonly string[] StepA = Rows(
			["................", ".+......#..#....", ".++.....##.##...", ".++##...#####...", "..####..###o##..", "..####..######o.", "...###...##++...", "....######++....", ".....#######....", ".....#######....", ".....##...##....", ".....oo...oo...."]);
		public static readonly string[] StepB = Rows(
			["................", ".+......#..#....", ".++.....##.##...", ".++##...#####...", "..####..###o##..", "..####..######o.", "...###...##++...", "....######++....", ".....#######....", ".....#######....", ".....##....##...", ".....oo....oo..."]);
		public static readonly string[] Sleep = Rows(
			["................", "................", "................", "...........#..#.", "..........#.+##.", "...........###..", ".++##.....#####.", ".++##########+#.", ".++##########+o.", ".##############.", ".############...", "................"]);
		public static readonly string[] Stretch = Rows(
			["................", ".+......#..#....", ".++.....##.##...", ".++##...#####...", "..####..###o##..", "..####..######o.", "...###...##++...", "....######++....", ".....#######....", ".....#######....", ".....##....##...", ".....oo....oo..."]);
	}

	private static class Panda
	{
		public static readonly string[] Sit = Rows(
			["...oo......oo...", "..ooo.####.ooo..", "..oo########oo..", "...##oo##oo##...", "...##oo++oo##...", "....##++++##....", "....oo####oo....", "...oo++++++oo...", "...##++++++##...", "....##++++##....", "....oo++++oo....", "....ooo..ooo...."]);
		public static readonly string[] Blink = Rows(
			["...oo......oo...", "..ooo.####.ooo..", "..oo########oo..", "...##oo##oo##...", "...####++####...", "....##++++##....", "....oo####oo....", "...oo++++++oo...", "...##++++++##...", "....##++++##....", "....oo++++oo....", "....ooo..ooo...."]);
		public static readonly string[] StepA = Rows(
			["...oo......oo...", "..ooo.####.ooo..", "..oo########oo..", "...##oo##oo##...", "...##oo++oo##...", "....##++++##....", "....oo####oo....", "...oo++++++oo...", "...##++++++##...", "....##++++##....", "....oo++++oo....", "....ooo..ooo...."]);
		public static readonly string[] StepB = Rows(
			["...oo......oo...", "..ooo.####.ooo..", "..oo########oo..", "...##oo##oo##...", "...##oo++oo##...", "....##++++##....", "....oo####oo....", "...oo++++++oo...", "...##++++++##...", "....##++++##....", "....oo++++oo....", "....ooo...ooo..."]);
		public static readonly string[] Sleep = Rows(
			["................", "................", "................", "................", ".......ooo...oo.", ".......o#######.", "........#######.", "..########oo#oo.", ".###+++++##o#oo.", ".ooo+++++###oo#.", ".ooooo#ooo......", "...ooo.ooo......"]);
		public static readonly string[] Stretch = Rows(
			["...oo......oo...", "..ooo.####.ooo..", "..oo########oo..", "...##oo##oo##...", "...##oo++oo##...", "....##++++##....", "....oo####oo....", "...oo++++++oo...", "...##++++++##...", "....##++++##....", "....oo++++oo....", "....ooo...ooo..."]);
	}
}
