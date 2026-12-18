using System;
using System.Collections.Generic;
using System.Reflection;

namespace Glimbar.Core.Media.Lyrics;

[DefaultMember("Item")]
public sealed class ParticleEmissionField
{
	private readonly double[] _emission;

	private readonly double[] _capacity;

	private readonly double[] _baseCapacity;

	private readonly bool[] _suppressed;

	public double Width { get; }

	public double CellWidth { get; }

	public ParticleEmissionField(double width, double cellWidth, double maxCapacity,
		double edgeFadeWidth, double variation = 0.0, int seed = 0)
	{
		Width = Math.Max(0.0, width);
		CellWidth = Math.Max(0.5, cellWidth);
		int cellCount = (int)Math.Floor(Width / CellWidth);
		_emission = new double[cellCount];
		_capacity = new double[cellCount];
		_baseCapacity = new double[cellCount];
		_suppressed = new bool[cellCount];
		for (int index = 0; index < cellCount; index++)
		{
			double cellCenter = ((double)index + 0.5) * CellWidth;
			double edgeDistance = Math.Min(cellCenter, Width - cellCenter);
			double edgeFactor = ((edgeFadeWidth <= 0.0) ? 1.0 : Math.Clamp(edgeDistance / edgeFadeWidth, 0.0, 1.0));
			_baseCapacity[index] = maxCapacity * edgeFactor * edgeFactor * (3.0 - 2.0 * edgeFactor)
				* (1.0 - Math.Clamp(variation, 0.0, 1.0) * PulseShape(index, seed));
			_capacity[index] = _baseCapacity[index];
		}
	}

	private static double PulseShape(int index, int seed)
	{
		double phase = (double)(seed % 997) * 0.618;
		return 0.5 + 0.3 * Math.Sin((double)index * 0.23 + phase) + 0.2 * Math.Sin((double)index * 0.61 + phase * 2.3);
	}

	public int GetCellCount()
	{
		return _emission.Length;
	}

	public double GetCellEmission(int index)
	{
		return _emission[index];
	}

	public double GetCellCapacity(int index)
	{
		return _capacity[index];
	}

	public double GetTotalEmission()
	{
		double total = 0.0;
		foreach (double emission in _emission)
		{
			total += emission;
		}
		return total;
	}

	public bool IsEmpty()
	{
		for (int index = 0; index < _emission.Length; index++)
		{
			if (_emission[index] > 0.0)
			{
				return false;
			}
		}
		return true;
	}

	public bool ApplySpans(IReadOnlyList<(double From, double To)> spans)
	{
		bool changed = false;
		for (int index = 0; index < GetCellCount(); index++)
		{
			double cellCenter = ((double)index + 0.5) * CellWidth;
			bool suppressed = false;
			foreach (var span in spans)
			{
				suppressed |= cellCenter >= span.From && cellCenter <= span.To;
			}
			if (suppressed != _suppressed[index])
			{
				changed = true;
				_suppressed[index] = suppressed;
				_capacity[index] = (suppressed ? 0.0 : _baseCapacity[index]);
				_emission[index] = Math.Min(_emission[index], _capacity[index]);
			}
		}
		return changed;
	}

	private int GetIndexAt(double position)
	{
		if (!(position < 0.0) && !(position >= (double)GetCellCount() * CellWidth))
		{
			return (int)(position / CellWidth);
		}
		return -1;
	}

	public double Sample(double position)
	{
		if (GetCellCount() == 0 || position < 0.0 || position > Width)
		{
			return 0.0;
		}
		double cellPosition = position / CellWidth - 0.5;
		int leftIndex = (int)Math.Floor(cellPosition);
		double fraction = cellPosition - (double)leftIndex;
		double left = _emission[Math.Clamp(leftIndex, 0, GetCellCount() - 1)];
		double right = _emission[Math.Clamp(leftIndex + 1, 0, GetCellCount() - 1)];
		return left + (right - left) * fraction;
	}

	public bool TryAdd(double position, double amount)
	{
		int cellIndex = GetIndexAt(position);
		if (cellIndex < 0 || _emission[cellIndex] >= _capacity[cellIndex])
		{
			return false;
		}
		_emission[cellIndex] = Math.Min(_capacity[cellIndex], _emission[cellIndex] + amount);
		return true;
	}

	public void Diffuse(double amount)
	{
		for (int index = 0; index + 1 < GetCellCount(); index++)
		{
			Transfer(index, index + 1, amount);
		}
		for (int index = GetCellCount() - 1; index > 0; index--)
		{
			Transfer(index, index - 1, amount);
		}
	}

	private void Transfer(int fromIndex, int toIndex, double maxDelta)
	{
		double excess = _emission[fromIndex] - _emission[toIndex] - maxDelta;
		if (!(excess <= 0.0))
		{
			double transfer = Math.Min(excess / 2.0, _capacity[toIndex] - _emission[toIndex]);
			if (!(transfer <= 0.0))
			{
				_emission[fromIndex] -= transfer;
				_emission[toIndex] += transfer;
			}
		}
	}

	public List<(double X, double Amount)> DrainAround(double center, double radius, double amount)
	{
		List<(double, double)> drained = new List<(double, double)>();
		if (radius <= 0.0 || amount <= 0.0)
		{
			return drained;
		}
		for (int index = 0; index < GetCellCount(); index++)
		{
			double cellCenter = ((double)index + 0.5) * CellWidth;
			double distance = Math.Abs(cellCenter - center);
			if (!(distance > radius) && !(_emission[index] <= 0.0))
			{
				double drainedAmount = Math.Min(_emission[index], amount * (1.0 - distance / radius * 0.6));
				_emission[index] -= drainedAmount;
				drained.Add((cellCenter, drainedAmount));
			}
		}
		return drained;
	}

	public List<(double X, double Amount)> DrainAll()
	{
		List<(double, double)> drained = new List<(double, double)>();
		for (int index = 0; index < GetCellCount(); index++)
		{
			if (!(_emission[index] <= 0.0))
			{
				drained.Add((((double)index + 0.5) * CellWidth, _emission[index]));
				_emission[index] = 0.0;
			}
		}
		return drained;
	}

	public void Decay(double amount)
	{
		if (!(amount <= 0.0))
		{
			for (int index = 0; index < GetCellCount(); index++)
			{
				_emission[index] = Math.Max(0.0, _emission[index] - amount);
			}
		}
	}
}
