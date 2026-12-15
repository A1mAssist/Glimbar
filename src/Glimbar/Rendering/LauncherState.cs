using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Rendering;

public record struct LauncherState(IReadOnlyList<LaunchSlot> Slots, bool Recording, bool RecordingSupported, Func<CaptureKind, IReadOnlyList<CaptureItem>>? Captures = null, Func<string, SKImage?>? Thumbnail = null);
