namespace Quake.Mods.Mg3;

[Hide]
public sealed class RepeatingExplosion : Hipnotic.Exploder
{
	[Property] public int Count { get; set; }
	[Property] public float Variation { get; set; }
	private TimeUntil next;
	private bool running;

	public override void Activate( GameObject user = null )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed ) return;
		running = true;
		if ( Delay > 0 )
		{
			next = Delay;
			Delay = 0;
			return;
		}
		ExplodeAt( WorldPosition );
		if ( Count > 0 && --Count == 0 ) GameObject.Destroy();
		else next = Interval + Variation * Game.Random.Float();
	}

	protected override void OnFixedUpdate()
	{
		if ( running && next <= 0 ) Activate();
	}
}
