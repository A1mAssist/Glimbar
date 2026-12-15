using System;
using System.Collections.Generic;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Rendering;

public record struct RemindersState(IReadOnlyList<Reminder> Items, bool Open, DateTimeOffset Now);
