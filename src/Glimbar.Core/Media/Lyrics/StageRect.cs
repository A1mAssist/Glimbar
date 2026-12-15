namespace Glimbar.Core.Media.Lyrics;

public record struct StageRect(float Left, float Top, float Right, float Bottom)
{
	public bool Contains(float x, float y) => x >= Left && x <= Right && y >= Top && y <= Bottom;

	public StageRect Inflate(float amount) => new(Left - amount, Top - amount, Right + amount, Bottom + amount);
}
