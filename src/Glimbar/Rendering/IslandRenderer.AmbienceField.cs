namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public record struct AmbienceField(float Left, float Top, float Width, float Span, float Bottom, float Time)
	{
		public float GetParticleVerticalOffset(float startFraction, float speed) =>
			(startFraction * Span + Time * speed) % Span;

		public float GetParticleHorizontalPosition(float startFraction, float offset)
		{
			float period = Width + 20f;
			float wrapped = (startFraction * Width + offset) % period;
			return Left + (wrapped + Width + 20f) % period - 10f;
		}

		public bool IsOutsideVerticalBounds(float y) => y > Bottom + 10f || y < Top - 14f;
	}
}
