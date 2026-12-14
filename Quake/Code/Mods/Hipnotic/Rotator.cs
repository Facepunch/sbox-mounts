namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Rotator : RotatingBrush
{
	[Property] public Angles DegreesPerSecond { get; set; }
	[Property] public float RampSeconds { get; set; }
	[Property] public bool StartOn { get; set; }
	[Property] public bool CanStop { get; set; }

	private bool running;
	private float speed;
	private Angles angles;

	protected override void OnStart()
	{
		running = StartOn;
		speed = running ? 1 : 0;
		base.OnStart();
	}

	public void Activate()
	{
		if ( Networking.IsHost && (!running || CanStop) ) running = !running;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || (!running && speed <= 0) ) return;
		float target = running ? 1 : 0;
		speed = RampSeconds > 0 ? speed.Approach( target, Time.Delta / RampSeconds ) : target;
		angles = (angles + DegreesPerSecond * (speed * Time.Delta)).Normal;
		Turn( angles );
	}
}
