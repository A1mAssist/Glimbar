using System.Collections.Generic;

namespace Glimbar.Platform.Windows;

public sealed record RateLine(string Code, double Rate, double? ChangePercent, IReadOnlyList<double> Week);
