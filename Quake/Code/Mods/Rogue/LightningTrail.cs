namespace Quake.Mods.Rogue;

[Hide]
public sealed class LightningTrail : Component
{
	public enum NodeType { Start, Relay, End }
	[Property] public NodeType Kind { get; set; }
	[Property] public bool Toggle { get; set; }
	[Property] public bool StartOn { get; set; }
	[Property] public LightningTrail Endpoint { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float ChainDelay { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public Model Bolt { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public Doo OnChain { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Firing { get; set; }
	private readonly LightningBeam beam = new();
	private SoundHandle playback;
	private TimeUntil finish, next, flash;
	private bool switchedOn, pending;

	protected override void OnStart()
	{
		switchedOn = StartOn;
		if ( Networking.IsHost && StartOn && Kind == NodeType.Start )
		{
			Firing = true;
			finish = float.PositiveInfinity;
			next = 0.1f;
		}
	}

	public void Activate( GameObject caller = null )
	{
		if ( !Networking.IsHost ) return;
		if ( Toggle )
		{
			if ( !caller.IsValid() || caller.GetComponent<LightningTrail>() is not { Kind: NodeType.End } )
				switchedOn = !switchedOn;
			if ( !switchedOn ) return;
		}
		pending = Kind == NodeType.End;
		Firing = !pending;
		finish = Duration == 0 ? 0.3f : Duration;
		next = pending ? Delay : 0;
		if ( Firing ) Pulse();
	}

	private float Delay => ChainDelay == 0 ? 0.3f : ChainDelay;

	protected override void OnFixedUpdate()
	{
		if ( Firing && !Application.IsHeadless && flash <= 0 )
		{
			beam.Show( Scene.SceneWorld, Bolt, WorldPosition, TargetPosition );
			playback?.Stop();
			playback = MapAudio.PlayLocal( Sound, WorldPosition, 1 );
			flash = 0.05f;
		}
		if ( !Networking.IsHost || next > 0 ) return;
		if ( Firing ) Pulse();
		else if ( pending )
		{
			pending = false;
			RunDoo( OnChain, c => c.SetArgument( "user", GameObject ) );
		}
	}

	// Quake's find returns worldspawn for an unresolved target.
	private Vector3 TargetPosition => Endpoint.IsValid() ? Endpoint.WorldPosition : GameObject.Parent?.WorldPosition ?? Vector3.Zero;

	private void Pulse()
	{
		LightningBeam.DamageAlong( this, WorldPosition, TargetPosition, Damage == 0 ? 25 : Damage );
		if ( !this.IsValid() || GameObject.IsDestroyed ) return;
		Firing = finish >= 0;
		pending = !Firing;
		next = Firing ? System.MathF.Max( 0, (float)next + 0.05f ) : Delay;
	}

	protected override void OnDisabled()
	{
		playback?.Stop();
		beam.Clear();
	}
}
