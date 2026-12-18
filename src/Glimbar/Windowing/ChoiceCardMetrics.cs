using System.Windows;

namespace Glimbar.Windowing;

internal readonly record struct ChoiceCardMetrics(
	double MinItemWidth, int MaxColumns, double CardHeight, double NaturalWidth, Thickness Padding);
