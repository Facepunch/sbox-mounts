namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class LightningTrap : Component
{
	[Property] public Model Bolt { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public Vector3? Endpoint { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float StartOffset { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public bool StartsOn { get; set; }
	[Property] public bool RandomInterval { get; set; }

	private readonly LightningBeam beam = new();
	private bool running, inCycle;
	private TimeUntil next, cycleEnd, restart, nextSound;

	protected override void OnStart()
	{
		running = StartsOn;
		next = System.MathF.Max( 0.25f, StartOffset + Interval );
	}

	public void Toggle()
	{
		if ( !Networking.IsHost ) return;
		running = !running;
		if ( running ) next = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Automatic || next > 0 ) return;
		if ( running ) Fire();
		if ( !inCycle )
		{
			inCycle = true;
			cycleEnd = Duration - 0.1f;
			nextSound = System.MathF.Max( Duration - 0.1f, 0.3f );
			restart = System.MathF.Max( Duration, RandomInterval ? Interval * Game.Random.Float() : Interval );
		}
		if ( cycleEnd > 0 ) next = 0.2f;
		else { inCycle = false; next = restart; }
	}

	public void Fire()
	{
		if ( !Networking.IsHost ) return;
		if ( nextSound <= 0 && Sound is not null )
		{
			MapAudio.Play( Sound, WorldPosition );
			if ( !Automatic ) nextSound = 0.1f;
		}
		var start = WorldPosition;
		var end = Endpoint ?? Scene.Trace.Ray( start, start + WorldRotation.Forward * 600 )
			.WithoutTags( "trigger", "player", "npc", "playerclip" ).Run().EndPosition;
		var delta = end - start;
		if ( delta.LengthSquared < 0.001f ) return;
		float extra = (30 - delta.Length % 30) % 30 * 0.5f;
		var offset = delta.Normal * extra;
		_ = Discharge( start - offset, end + offset );
	}

	private async Task Discharge( Vector3 start, Vector3 end )
	{
		TimeUntil finish = Duration;
		do
		{
			Show( start, end );
			LightningBeam.DamageAlong( this, start, end, Damage );
			if ( Duration <= 0.1f ) return;
			await GameTask.DelaySeconds( 0.1f );
		} while ( this.IsValid() && Active && finish >= 0 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Show( Vector3 start, Vector3 end )
	{
		if ( !Application.IsHeadless ) beam.Show( Scene.SceneWorld, Bolt, start, end );
	}

	protected override void OnDisabled() => beam.Clear();
}
