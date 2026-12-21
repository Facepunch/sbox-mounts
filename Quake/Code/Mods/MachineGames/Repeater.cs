namespace Quake.Mods.MachineGames;

[Hide]
public sealed class Repeater : Component
{
	[Property] public float Interval { get; set; }
	[Property] public float Variation { get; set; }
	[Property] public bool StartsOn { get; set; }
	[Property] public Doo OnPulse { get; set; }
	private bool running;
	private TimeUntil next;

	protected override void OnStart()
	{
		if ( StartsOn && Networking.IsHost ) Toggle();
	}

	public void Toggle()
	{
		if ( !Networking.IsHost ) return;
		running = !running;
		if ( running ) Schedule();
	}

	private void Schedule() => next = Interval + Variation * Game.Random.Float();

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !running || next > 0 ) return;
		Schedule();
		this.RunDoo( OnPulse );
	}
}
