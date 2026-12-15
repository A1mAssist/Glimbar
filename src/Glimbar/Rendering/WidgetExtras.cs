using System;
using System.Collections.Generic;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public record struct WidgetExtras(
	IReadOnlyList<TodoItem>? Todos,
	ClockCity? City,
	SKImage? Photo,
	string PhotoStatus,
	IReadOnlyList<BluetoothDeviceInfo>? Devices,
	string Note = "",
	string CountdownTitle = "",
	DateOnly? CountdownDate = null,
	string CalcLine = "",
	string CalcAnswer = "",
	RatesSnapshot? Rates = null,
	IReadOnlyList<SiteStatus>? Sites = null,
	PingStats? Ping = null,
	string PingHost = "",
	AppTimeLog? Screen = null,
	IReadOnlyList<ClockCity>? Cities = null,
	string Words = "",
	string ClockStyle = "world");
