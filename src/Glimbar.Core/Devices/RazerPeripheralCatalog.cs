using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.Devices;

/// <summary>
/// Razer peripherals that report a real battery over the 91-byte Protocol 25 feature
/// channel. Mirrored from OpenSynapse's RazerHid catalog (including its code-added models)
/// and RazerKeyboardService battery allowlist. Mains-powered keyboards and Blade laptop
/// controllers answer the same class 7 commands with meaningless values, so membership in
/// this table is the only admission check.
/// </summary>
public static class RazerPeripheralCatalog
{
	public readonly record struct Entry(ushort ProductId, string Name, BatteryDevice Kind, byte TransactionId, bool SupportsCharging);

	private static readonly IReadOnlyDictionary<ushort, Entry> Entries = BuildEntries();

	public static bool TryGet(ushort productId, out Entry entry) => Entries.TryGetValue(productId, out entry);

	public static bool TryResolve(string? devicePath, out Entry entry)
	{
		entry = default;
		if (string.IsNullOrEmpty(devicePath)) return false;
		int vendor = devicePath.IndexOf("vid_1532", StringComparison.OrdinalIgnoreCase);
		if (vendor < 0 || vendor + 8 >= devicePath.Length || devicePath[vendor + 8] is not ('&' or '#')) return false;
		int pid = devicePath.IndexOf("pid_", vendor + 8, StringComparison.OrdinalIgnoreCase);
		if (pid < 0 || pid + 8 > devicePath.Length) return false;
		if (pid + 8 < devicePath.Length && devicePath[pid + 8] is not ('&' or '#')) return false;
		return ushort.TryParse(devicePath.AsSpan(pid + 4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort productId)
			&& Entries.TryGetValue(productId, out entry);
	}

	private static IReadOnlyDictionary<ushort, Entry> BuildEntries()
	{
		Entry[] table =
		[
			new(0x001F, "Razer Naga Epic", BatteryDevice.Mouse, 0x3F, true),
			new(0x0024, "Razer Mamba 2012 (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0025, "Razer Mamba 2012 (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0032, "Razer Ouroboros", BatteryDevice.Mouse, 0x3F, true),
			new(0x003E, "Razer Naga Epic Chroma (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x003F, "Razer Naga Epic Chroma (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0044, "Razer Mamba Chroma (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0045, "Razer Mamba Chroma (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0059, "Razer Lancehead (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x005A, "Razer Lancehead (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0062, "Razer Atheris (Receiver)", BatteryDevice.Mouse, 0x3F, false),
			new(0x0069, "Razer Mamba Hyperflux", BatteryDevice.Mouse, 0x3F, true),
			new(0x006F, "Razer Lancehead Wireless (Receiver)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0070, "Razer Lancehead Wireless (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0072, "Razer Mamba Wireless (Receiver)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0073, "Razer Mamba Wireless (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0075, "Razer Turret Mouse Xbox One Edition", BatteryDevice.Mouse, 0x3F, true),
			new(0x0077, "Razer Pro Click (Receiver)", BatteryDevice.Mouse, 0x3F, true),
			new(0x007A, "Razer Viper Ultimate (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x007B, "Razer Viper Ultimate (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x007C, "Razer DeathAdder V2 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x007D, "Razer DeathAdder V2 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0080, "Razer Pro Click (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0083, "Razer Basilisk X HyperSpeed", BatteryDevice.Mouse, 0x3F, false),
			new(0x0086, "Razer Basilisk Ultimate", BatteryDevice.Mouse, 0x3F, true),
			new(0x0088, "Razer Basilisk Ultimate (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x008F, "Razer Naga Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0090, "Razer Naga Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x0094, "Razer Orochi V2 (Receiver)", BatteryDevice.Mouse, 0x3F, false),
			new(0x0095, "Razer Orochi V2 (Bluetooth)", BatteryDevice.Mouse, 0x3F, false),
			new(0x009A, "Razer Pro Click Mini (Receiver)", BatteryDevice.Mouse, 0x3F, false),
			new(0x009C, "Razer DeathAdder V2 X HyperSpeed", BatteryDevice.Mouse, 0x1F, false),
			new(0x009E, "Razer Viper Mini SE (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x009F, "Razer Viper Mini SE (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00A5, "Razer Viper V2 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00A6, "Razer Viper V2 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00A7, "Razer Naga V2 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00A8, "Razer Naga V2 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00AA, "Razer Basilisk V3 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00AB, "Razer Basilisk V3 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00AF, "Razer Cobra Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00B0, "Razer Cobra Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00B3, "Razer HyperPolling Wireless Dongle", BatteryDevice.Other, 0x3F, true),
			new(0x00B4, "Razer Naga V2 HyperSpeed (Receiver)", BatteryDevice.Mouse, 0x3F, false),
			new(0x00B6, "Razer DeathAdder V3 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00B7, "Razer DeathAdder V3 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00B8, "Razer Viper V3 HyperSpeed", BatteryDevice.Mouse, 0x1F, false),
			new(0x00B9, "Razer Basilisk V3 X HyperSpeed", BatteryDevice.Mouse, 0x3F, false),
			new(0x00BE, "Razer DeathAdder V4 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00BF, "Razer DeathAdder V4 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C0, "Razer Viper V3 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C1, "Razer Viper V3 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C2, "Razer DeathAdder V3 Pro HyperPolling (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C3, "Razer DeathAdder V3 Pro HyperPolling (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C4, "Razer DeathAdder V3 HyperSpeed (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C5, "Razer DeathAdder V3 HyperSpeed (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C7, "Razer Pro Click V2 Vertical Edition (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00C8, "Razer Pro Click V2 Vertical Edition (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00CC, "Razer Basilisk V3 Pro 35K (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00CD, "Razer Basilisk V3 Pro 35K (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00D0, "Razer Pro Click V2 (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00D1, "Razer Pro Click V2 (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00D3, "Razer Basilisk Mobile (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00D4, "Razer Basilisk Mobile (Receiver)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00D6, "Razer Basilisk V3 Pro 35K Phantom Green Edition (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00D7, "Razer Basilisk V3 Pro 35K Phantom Green Edition (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00DA, "Razer Cobra HyperSpeed (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00DB, "Razer Cobra HyperSpeed (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00DD, "Razer Boomslang 20th Anniversary Edition", BatteryDevice.Mouse, 0x3F, true),
			new(0x00DE, "Razer Viper V3 Pro SE (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00DF, "Razer Viper V3 Pro SE (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E0, "Razer Orochi V2", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E2, "Razer Basilisk V4 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E3, "Razer Basilisk V4 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E5, "Razer Viper V4 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E6, "Razer Viper V4 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E7, "Razer Naga V3 Pro (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00E8, "Razer Naga V3 Pro (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00EA, "Razer Basilisk V4 HyperSpeed (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00EB, "Razer Basilisk V4 HyperSpeed (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00EF, "Razer DeathAdder V4 Pro Carbon Fiber Edition (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0x00F0, "Razer DeathAdder V4 Pro Carbon Fiber Edition (Wireless)", BatteryDevice.Mouse, 0x3F, true),
			new(0x023E, "Razer Turret Keyboard Xbox One Edition", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0249, "Razer Pro Type", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0258, "Razer BlackWidow V3 Mini HyperSpeed (Wired)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x025A, "Razer BlackWidow V3 Pro Wired", BatteryDevice.Keyboard, 0x1F, true),
			new(0x025C, "Razer BlackWidow V3 Pro 2.4 Ghz Wireless", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0271, "Razer BlackWidow V3 Mini HyperSpeed (Wireless)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0277, "Razer Pro Type Ultra", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0290, "Razer DeathStalker V2 Pro (Wireless)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0292, "Razer DeathStalker V2 Pro (Wired)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0296, "Razer DeathStalker V2 Pro TKL (Wireless)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x0298, "Razer DeathStalker V2 Pro TKL (Wired)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02B3, "Razer BlackWidow V4 Pro 75%", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02B9, "Razer BlackWidow V4 Mini HyperSpeed (Wired)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02BA, "Razer BlackWidow V4 Mini HyperSpeed (Wireless)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02C4, "Razer Pro Type Ergo", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02CC, "Razer BlackWidow V4 Low-profile HyperSpeed", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02D4, "Razer BlackWidow V4 Low-profile Tenkeyless HyperSpeed", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02D5, "Razer BlackWidow V4 Tenkeyless HyperSpeed (Wireless)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02D7, "Razer BlackWidow V4 Tenkeyless HyperSpeed (Wired)", BatteryDevice.Keyboard, 0x1F, true),
			new(0x02F4, "Razer Reclusa Mini 65%", BatteryDevice.Keyboard, 0x1F, true),
			new(0xB005, "Razer Viper V4 HyperSpeed", BatteryDevice.Mouse, 0x3F, true),
			new(0xB007, "Razer DeathAdder V4 HyperSpeed", BatteryDevice.Mouse, 0x3F, true),
			new(0xB00A, "Razer Basilisk V3 Pro 35K - Xbox 25 Anniversary Edition (Wired)", BatteryDevice.Mouse, 0x3F, true),
			new(0xB00B, "Razer Basilisk V3 Pro 35K - Xbox 25 Anniversary Edition (Wireless)", BatteryDevice.Mouse, 0x3F, true),
		];
		Dictionary<ushort, Entry> entries = new Dictionary<ushort, Entry>(table.Length);
		foreach (Entry entry in table)
		{
			entries.Add(entry.ProductId, entry);
		}
		return entries;
	}
}
