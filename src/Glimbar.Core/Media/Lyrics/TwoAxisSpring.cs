namespace Glimbar.Core.Media.Lyrics;

public sealed class TwoAxisSpring
{
	private readonly SpringState _x;
	private readonly SpringState _y;

	public TwoAxisSpring(SpringSpec spec, SpringVector initialPosition)
	{
		_x = new SpringState(spec, initialPosition.X);
		_y = new SpringState(spec, initialPosition.Y);
	}

	public SpringSpec Spec => _x.Spec;
	public SpringVector Position => new(_x.Position, _y.Position);
	public SpringVector Velocity => new(_x.Velocity, _y.Velocity);
	public SpringVector Target => new(_x.Target, _y.Target);
	public bool IsSettled => _x.IsSettled && _y.IsSettled;

	public void SetSpec(SpringSpec spec)
	{
		_x.Spec = spec;
		_y.Spec = spec;
	}

	public void SetTarget(SpringVector target)
	{
		_x.SetTarget(target.X);
		_y.SetTarget(target.Y);
	}

	public void SnapTo(SpringVector target)
	{
		_x.SnapTo(target.X);
		_y.SnapTo(target.Y);
	}

	public void SnapX(float value) => _x.SnapTo(value);

	public SpringVector Step(float deltaSeconds)
	{
		_x.Step(deltaSeconds);
		_y.Step(deltaSeconds);
		return Position;
	}
}
