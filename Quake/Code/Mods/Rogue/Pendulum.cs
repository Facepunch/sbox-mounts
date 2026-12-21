namespace Quake.Mods.Rogue;

[Hide]
public sealed class Pendulum : Component
{
	[Property] public SkinnedModelRenderer Blade { get; set; }
	[Property] public BoxCollider Field { get; set; }
	[Property] public bool AlongX { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public string SwingSound { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public Model Debris { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Started { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil StartTime { get; set; }
	private TimeUntil nextHitSound;
	private int previous = -1, kick;
	private readonly HashSet<GameObject> struck = [];

	// Retail defines a separate blade hitbox and hold duration for each model pose.
	private static readonly (int Min, int Max, int Bottom, int Top, int Ticks)[] swing =
	[
		(-176,-120,48,128,17), (-172,-112,12,88,15), (-160,-96,-22,50,13),
		(-138,-70,-51,17,11), (-110,-38,-72,-8,9), (-76,0,-83,-23,7),
		(-40,40,-88,-32,5), (0,76,-83,-23,7), (38,100,-72,-8,9),
		(70,138,-51,17,11), (96,160,-22,50,13), (112,172,12,88,15), (120,176,48,128,17)
	];
	private static readonly string[] poses = Enumerable.Range( 0, swing.Length ).Select( AliasModel.Channel ).ToArray();
	private static readonly int halfCycle = swing.Sum( frame => frame.Ticks );

	protected override void OnStart()
	{
		if ( Automatic ) Activate();
	}

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		Started = true;
		StartTime = Delay == 0 ? 1 : Delay;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Field.IsValid() ) return;
		if ( Started && StartTime <= 0 )
		{
			int tick = (int)(-(float)StartTime * 100) % (halfCycle * 2);
			bool returning = tick >= halfCycle;
			tick %= halfCycle;
			int i = 0;
			while ( i < swing.Length - 1 && tick >= swing[i].Ticks )
			{
				tick -= swing[i].Ticks;
				i++;
			}
			int step = returning ? 13 + i : i;
			if ( step != previous ) SetPose( step, returning ? 12 - i : i );
		}
		if ( !Networking.IsHost ) return;
		struck.Clear();
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<IDamageable>() is not { Health: >= 1 } target
				|| target is not Component actor || !struck.Add( actor.GameObject ) ) continue;
			if ( nextHitSound <= 0 )
			{
				MapAudio.Play( HitSound, WorldPosition );
				nextHitSound = 1;
			}
			var body = actor.GetComponent<Rigidbody>();
			var velocity = body.IsValid() ? body.Velocity : Vector3.Zero;
			velocity = (AlongX ? velocity.WithX( kick * 250 ) : velocity.WithY( -kick * 250 )).WithZ( 200 );
			if ( body.IsValid() ) PushVolume.SetVelocity( body, velocity );
			var hit = actor.WorldPosition;
			target.OnDamage( new DamageInfo( Damage == 0 ? 5 : Damage, GameObject, GameObject ) { Origin = WorldPosition, Position = hit } );
			MeatSpray.Emit( Debris, hit, velocity );
		}
	}

	private void SetPose( int step, int pose )
	{
		var (min, max, bottom, top, _) = swing[pose];
		if ( step == 21 ) max = -28;
		if ( step == 22 ) min = -172;
		Field.Center = new Vector3( 0, (min + max) * 0.5f, (bottom + top) * 0.5f );
		Field.Scale = new Vector3( 16, max - min, top - bottom );
		if ( Blade.IsValid() && !Application.IsHeadless )
		{
			int oldPose = previous < 13 ? previous : 25 - previous;
			if ( oldPose > 0 ) Blade.Morphs.Set( poses[oldPose], 0, 0 );
			if ( pose > 0 ) Blade.Morphs.Set( poses[pose], 1, 0 );
		}
		if ( Networking.IsHost && step is 3 or 16 ) MapAudio.Play( SwingSound, WorldPosition, 0.5f );
		kick = step < 14 ? 1 : -1;
		previous = step;
	}
}
