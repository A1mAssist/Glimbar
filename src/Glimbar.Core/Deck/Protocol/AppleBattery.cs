using System;

namespace Glimbar.Core.Deck.Protocol;

public record struct AppleBattery(ushort Model, int? Left, int? Right, int? Case, bool Charging)
{
	public int? Level
	{
		get
		{
			int? leftLevel = Left;
			int? rightLevel = Right;
			return leftLevel.HasValue && rightLevel.HasValue
				? Math.Min(leftLevel.Value, rightLevel.Value)
				: leftLevel ?? rightLevel;
		}
	}
}
