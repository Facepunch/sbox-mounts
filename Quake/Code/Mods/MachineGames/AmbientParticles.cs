namespace Quake.Mods.MachineGames;

[Hide]
public sealed class AmbientParticles : Component
{
	public enum Shape { Embers, Shell, Fountain }
	[Property] public Shape Pattern { get; set; }
	[Property] public Vector3 Area { get; set; }
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Jitter { get; set; }
	[Property] public Color32[] Colors { get; set; }
	[Property] public bool StartOnUse { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Started { get; set; }
	private ParticleEffect particles;
	private TimeUntil next;

	public void Activate()
	{
		if ( Networking.IsHost ) Started = true;
	}

	protected override void OnStart() => Schedule();

	private void Schedule() => next = Interval + Jitter * Game.Random.Float( 0, 1 );

	protected override void OnFixedUpdate()
	{
		if ( Application.IsHeadless || (StartOnUse && !Started) || next > 0 || Colors is not { Length: 8 } ) return;
		Schedule();
		if ( !particles.IsValid() )
		{
			particles = Splash.AddParticles( new GameObject( GameObject, true, "Particles" ) { NetworkMode = NetworkMode.Never } );
			particles.Lifetime = new ParticleFloat( 0, 0.4f );
		}

		var origin = WorldPosition;
		Vector3 direction;
		if ( Pattern == Shape.Shell )
		{
			var radial = new Vector3( Signed(), Signed(), Signed() * 0.5f ).Normal * Radius;
			origin += radial;
			direction = radial * -0.125f;
		}
		else
		{
			direction = new Vector3( Signed(), Signed(), Pattern == Shape.Embers ? Game.Random.Float( 2, 4 ) : 1 ) * Velocity;
			if ( Pattern == Shape.Embers ) origin += new Vector3( Signed() * Area.x, Signed() * Area.y, 0 );
		}
		int count = Pattern == Shape.Shell ? 3 : 2;
		for ( int i = 0; i < count; i++ )
		{
			var particle = particles.Emit( origin + new Vector3( Offset(), Offset(), Offset() ), 0 );
			particle.Color = Game.Random.FromArray( Colors );
			particle.Velocity = direction * 15;
			particle.Size = Vector3.One * 1.5f;
		}
	}

	private static float Signed() => Game.Random.Float( -1, 1 );
	private static int Offset() => Game.Random.Int( -8, 7 );
}
