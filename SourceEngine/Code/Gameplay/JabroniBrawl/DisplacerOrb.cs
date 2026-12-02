namespace Source1.JabroniBrawl;

public sealed class DisplacerOrb : Projectile
{
	const float ZapRadius = 110;
	const float ZapInterval = 0.2f;
	const float DetonationDelay = 0.5f;
	const string AmbientSound = "JB.Projectile.Displacer.Ambient";
	const string ChargeSound = "JB.Projectile.Displacer.Charge";
	const string ExplosionSound = "JB.Projectile.Displacer.Explode";

	[Sync( SyncFlags.FromHost )] public bool Stopped { get; private set; }
	TimeUntil _nextZap;
	TimeUntil _detonateAt;
	GameObject _orbEffect;
	SoundHandle _loop;
	bool _wasStopped;

	protected internal override BlastMode Blast => BlastMode.Traced;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 6 );

	protected override void OnStart()
	{
		base.OnStart();
		_nextZap = ZapInterval;
		if ( Application.IsDedicatedServer ) return;
		_orbEffect = MountedEffects.Attach( "jb_wep_displacer_orb", GameObject, MountName );
		_loop = PlayLoop( Stopped ? ChargeSound : AmbientSound );
		_wasStopped = Stopped;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || _wasStopped == Stopped ) return;
		_wasStopped = Stopped;
		_loop?.Stop();
		_loop = PlayLoop( ChargeSound );
	}

	SoundHandle PlayLoop( string sound ) => Sounds.Sound( sound, MountName ) is { } asset ? GameObject.PlaySound( asset ) : null;

	protected override bool Simulate()
	{
		if ( Stopped )
		{
			if ( _detonateAt <= 0 ) Explode( particle: "jb_wep_displacer_explode", sound: ExplosionSound );
			return false;
		}
		if ( _nextZap <= 0 )
		{
			_nextZap = ZapInterval;
			ZapNearby();
		}
		return true;
	}

	void ZapNearby()
	{
		foreach ( var victim in Scene.FindInPhysics( new Sphere( WorldPosition, ZapRadius ) )
			.Select( hit => hit.GetComponentInParent<IDamageable>() as Component ).Where( hit => hit.IsValid() ).Distinct() )
		{
			var target = victim.GameObject;
			if ( target == Attacker || target == GameObject || victim is not IDamageable health || health.Health <= 0 ) continue;
			var center = Npcs.CapturePoint( target );
			var trace = Scene.Trace.Ray( WorldPosition, center ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "projectile" ).UseHitboxes().Run();
			if ( trace.StartedSolid || trace.Hit && trace.GameObject?.GetComponentInParent<IDamageable>() != health ) continue;

			var damage = new DamageInfo( 5, Attacker, GameObject ) { Origin = WorldPosition, Position = trace.EndPosition };
			damage.Tags.Add( "shock" );
			damage.Tags.Add( "dissolve" );
			health.OnDamage( damage );
			ZapEffect( WorldPosition, trace.EndPosition );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ZapEffect( Vector3 start, Vector3 end )
	{
		if ( Application.IsDedicatedServer ) return;
		var travel = end - start;
		if ( travel.IsNearZeroLength ) return;
		Tracer.Create( "sprites/lgtning", start, travel.Normal, travel.Length, travel.Length,
			2, 4000, Mount.GameId, new Color32( 34, 255, 34, 255 ) );
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		var hit = contact.GameObject;
		var target = hit?.GetComponentInParent<PlayerController>()?.GameObject
			?? hit?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject
			?? hit?.GetComponentInParent<Rigidbody>()?.GameObject;
		if ( target.IsValid() ) DisplacerDestination.TryTeleport( target );
		StopForBlast();
	}

	internal void RelocateOwner()
	{
		if ( !Networking.IsHost || Stopped ) return;
		DisplacerDestination.TryTeleport( Attacker );
		StopForBlast();
	}

	void StopForBlast()
	{
		Velocity = Vector3.Zero;
		Stopped = true;
		_detonateAt = DetonationDelay;
	}

	protected override void OnDestroy()
	{
		_loop?.Stop();
		_orbEffect?.Destroy();
		base.OnDestroy();
	}
}
