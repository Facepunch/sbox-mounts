namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Clock : RotatingBrush
{
	[Property] public Angles Axis { get; set; }
	[Property] public float Period { get; set; } = 60;
	[Property] public float StartTurns { get; set; }
	[Property] public Doo OnRevolution { get; set; }
	private TimeSince elapsed;
	private TimeUntil next;
	private float previous;

	protected override void OnStart()
	{
		base.OnStart();
		elapsed = 0;
		next = 0.1f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 || Period <= 0 ) return;
		next = 1;
		float turns = elapsed / Period + StartTurns;
		float angle = (turns - System.MathF.Floor( turns )) * 360;
		Turn( Axis * angle );
		if ( angle <= previous && OnRevolution is not null ) RunDoo( OnRevolution );
		previous = angle;
	}
}
