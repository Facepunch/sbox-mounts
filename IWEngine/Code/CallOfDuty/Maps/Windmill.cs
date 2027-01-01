namespace IWEngine.CallOfDuty;

/// <summary>The sails of a windmill, which turn a bit faster or slower as they like.</summary>
[Hide]
public sealed class Windmill : Component
{
	const float Fastest = 6, Slowest = 20;

	float _time = Game.Random.Float( Fastest, Slowest ), _wanted = Slowest;
	TimeUntil _next;

	protected override void OnUpdate()
	{
		if ( _next )
		{
			_next = _time;
			_wanted = Math.Clamp( _time + Game.Random.Int( -1, 1 ), Fastest, Slowest );
		}
		_time = _time.Approach( _wanted, Time.Delta );
		LocalRotation *= Rotation.FromPitch( -360 / _time * Time.Delta );
	}
}
