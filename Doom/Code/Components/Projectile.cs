namespace Doom;

public sealed class Projectile : Component
{
	internal static readonly ThingType ImpShot = new( -3, "imp_fireball", ThingCategory.Projectile, "BAL1", "AB", 4, 6, 8,
		ThingTypeFlags.Bright, Death: new( "BAL1", "CDE", 6 ) );
	internal static readonly ThingType BaronShot = new( -4, "baron_fireball", ThingCategory.Projectile, "BAL7", "AB", 4, 6, 8,
		ThingTypeFlags.Bright, Death: new( "BAL7", "CDE", 6 ) );
	internal static readonly ThingType Plasma = new( -5, "plasma_bolt", ThingCategory.Projectile, "PLSS", "AB", 6, 13, 8,
		ThingTypeFlags.Bright, Death: new( "PLSE", "ABCDE", 4 ) );
	internal static readonly ThingType Rocket = new( -6, "rocket_projectile", ThingCategory.Projectile, "MISL", "A", 1, 11, 8,
		ThingTypeFlags.Bright, Death: new( "MISL", "BBBBCCCDD", 2 ) );
	internal static readonly ThingType BfgBall = new( -7, "bfg_ball", ThingCategory.Projectile, "BFS1", "AB", 4, 13, 8,
		ThingTypeFlags.Bright, Death: new( "BFE1", "ABCDEF", 8 ) );
	internal static readonly ThingType BfgFlash = new( -8, "bfg_flash", ThingCategory.Effect, "BFE2", "ABCD", 8, 0, 0, ThingTypeFlags.Bright );
	internal static readonly ThingType MancubusBall = new( -9, "mancubus_fireball", ThingCategory.Projectile, "MANF", "AB", 4, 6, 8,
		ThingTypeFlags.Bright, Death: new( "MISL", "BBBBCCCDD", 2 ) );
	internal static readonly ThingType ArachnotronPlasma = new( -10, "arachnotron_plasma", ThingCategory.Projectile, "APLS", "AB", 5, 13, 8,
		ThingTypeFlags.Bright, Death: new( "APBX", "ABCDE", 5 ) );
	internal static readonly ThingType Tracer = new( -11, "revenant_missile", ThingCategory.Projectile, "FATB", "AB", 2, 11, 8,
		ThingTypeFlags.Bright, Death: new( "FBXP", "AAAABBBCC", 2 ) );
	internal static readonly ThingType Smoke = new( -12, "missile_smoke", ThingCategory.Effect, "PUFF", "BCBCD", 4 );
	internal static readonly ThingType CacodemonBall = new( -13, "cacodemon_fireball", ThingCategory.Projectile, "BAL2", "AB", 4, 6, 8,
		ThingTypeFlags.Bright, Death: new( "BAL2", "CDE", 6 ) );
	internal static readonly ThingType[] Types = [ImpShot, BaronShot, Plasma, Rocket, BfgBall, BfgFlash, MancubusBall, ArachnotronPlasma, Tracer, Smoke, CacodemonBall, .. LegacyOfRust.Projectiles.All];
	[Property] public bool Pierces { get; set; }
	private float travelTime;
	[Property] public float BlastRadius { get; set; }
	[Property] public float FlightDuration { get; set; } = 60;
	[Property] public float ImpactDuration { get; set; }
	[Property] public int DamageStep { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public SoundEvent LaunchSound { get; set; }
	[Property] public SoundEvent ImpactSound { get; set; }
	private GameObject source;
	private System.Type immuneSpecies;

	internal Vector3 Velocity { get; set; }

	protected override void OnStart()
	{
		Velocity = WorldRotation.Forward * Speed;
	}

	internal static void Launch( string path, GameObject source, Ray ray, GameObject target = null )
	{
		var prefab = GameObject.GetPrefab( path );
		if ( !prefab.IsValid() || !prefab.GetComponent<Projectile>().IsValid() ) return;
		if ( source.GetComponent<Monster>() is { } monster )
			ray = new Ray( ray.Position, PartialInvisibility.Scatter( target ?? monster.Enemy, ray.Forward, 360f / 4096 ) );
		var shot = prefab.Clone( new Transform( ray.Position, Rotation.LookAt( ray.Forward ) ) );
		var projectile = shot.GetComponent<Projectile>();
		projectile.source = source;
		if ( shot.GetComponent<MissileTrail>() is { } trail )
		{
			trail.Tracking = ((int)(Time.Now * 35) & 1) == 0;
			trail.Target = target;
		}
		projectile.spray = shot.GetComponent<BfgSpray>();
		projectile.immuneSpecies = source.GetComponent<Beast>()?.GetType();
		if ( Networking.IsActive ) shot.NetworkSpawn();
		if ( projectile.LaunchSound is not null ) MapAudio.Play( projectile.LaunchSound, ray.Position, source.GetComponentInParent<PlayerController>() );
	}

	[Sync( SyncFlags.FromHost )] public bool Impacted { get; private set; }
	private TimeSince age = 0;
	private bool showingImpact;
	private BfgSpray spray;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Impacted && age >= 16f / 35 && spray.IsValid() )
		{
			spray.Fire( source );
			spray = null;
		}
		if ( age >= (Impacted ? ImpactDuration : FlightDuration) ) { GameObject.Destroy(); return; }
		if ( Impacted ) return;

		if ( !Pierces ) { Move( Time.Delta ); return; }
		travelTime += Time.Delta;
		while ( travelTime >= 1f / 35 && !Impacted )
		{
			travelTime -= 1f / 35;
			Move( 1f / 35 );
		}
	}

	private void Move( float delta )
	{
		var end = WorldPosition + Velocity * delta;
		var trace = Scene.Trace.Ray( WorldPosition, end ).Radius( Radius ).WithoutTags( "trigger" );
		if ( source.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( source );
		var hit = trace.Run();
		if ( Pierces )
		{
			while ( hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<IDamageable>() is Component actor )
			{
				trace = trace.IgnoreGameObjectHierarchy( actor.GameObject );
				((IDamageable)actor).OnDamage( new DamageInfo { Attacker = source.IsValid() ? source : GameObject, Weapon = GameObject,
					Position = hit.HitPosition, Origin = WorldPosition, Damage = Game.Random.Int( 2, 5 ) * DamageStep } );
				hit = trace.Run();
			}
		}
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit && !hit.StartedSolid ) return;

		Impacted = true;
		age = 0;
		if ( ImpactSound is not null ) MapAudio.Play( ImpactSound, WorldPosition );
		if ( hit.GameObject.IsValid() && (immuneSpecies is null || hit.GameObject.GetComponentInParent<Beast>()?.GetType() != immuneSpecies) )
			hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo
			{
				Attacker = source.IsValid() ? source : GameObject, Weapon = GameObject, Position = hit.HitPosition,
				Origin = WorldPosition, Damage = Game.Random.Int( 1, 8 ) * DamageStep
			} );
		if ( GetComponent<LegacyOfRust.BurningImpact>() is { } fire ) fire.Ignite( source );
		if ( BlastRadius > 0 )
		{
			var blast = new DamageInfo { Damage = 128, Attacker = source.IsValid() ? source : GameObject, Weapon = GameObject };
			blast.Tags.Add( "explosion" );
			RadiusDamage.ApplyDamage( new Sphere( WorldPosition, BlastRadius ), blast, 0, ignore: GameObject );
		}
	}

	protected override void OnUpdate()
	{
		if ( !Impacted || showingImpact ) return;
		showingImpact = true;
		if ( GetComponent<DirectionalSprite>() is { } directional ) directional.Enabled = false;
		if ( GetComponent<SpriteRenderer>() is not { } renderer ) return;
		renderer.PlaybackSpeed = 1;
		renderer.PlayAnimation( SpriteLoader.DeathAnimation );
	}
}
