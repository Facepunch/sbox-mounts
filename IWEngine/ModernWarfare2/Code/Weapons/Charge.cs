namespace ModernWarfareTwo;

/// <summary>A block of C4 or a claymore that was put somewhere. The host decides when it goes off, and everyone shows it.</summary>
[Title( "Modern Warfare 2 Charge" ), Category( "Modern Warfare 2" ), Icon( "dangerous" )]
public sealed class Charge : Component, Component.IDamageable
{
	const float Gravity = 800, Size = 1.5f, Reach = 44, Drop = 160, ShotReach = 5;
	/// <summary>How far a claymore sees, how wide, how close is too close, how fast someone has to be, and how long they have left.</summary>
	const float SeesFar = 192, SeesWide = 0.342f, TooClose = 20, Slowest = 4, Grace = 0.75f;
	const string Laser = "misc/claymore_laser", Blink = "misc/light_c4_blink";

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	/// <summary>Who put it there, see <see cref="Match"/>.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	[Sync( SyncFlags.FromHost )] bool Rests { get; set; }

	GameObject _attacker;
	Vector3 _velocity, _normal = Vector3.Up;
	bool _done;
	TimeUntil? _goes;
	/// <summary>What set it off, on the host: a bullet of someone else, one through a wall, or another blast.</summary>
	internal bool WasShot { get; private set; }
	internal bool WasPierced { get; private set; }
	internal bool WasChained { get; private set; }
	TimeUntil _nextLook;
	LiveEffect _light;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Look => Mount?.GetGun( GunName );
	bool IsClaymore => GunName == GunKind.Claymore;

	internal static void Put( Scene scene, GunKind kind, GameObject attacker, Vector3 from, Vector3 way )
	{
		var thing = scene.CreateObject( false );
		thing.Name = kind.Title;
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		// Bullets hit it, but nobody trips over it
		thing.Tags.Add( EnemySoldier.PassableTag );
		var charge = thing.AddComponent<Charge>();
		(charge.GunName, charge.Owner, charge._attacker) = (kind.Id, Match.FighterOf( attacker ), attacker);
		float yaw = way.EulerAngles.yaw;
		if ( kind.Id == GunKind.Claymore )
		{
			// Right in front of the feet, looking away
			var flat = Rotation.FromYaw( yaw ).Forward;
			SceneTraceResult trace( Vector3 a, Vector3 b ) => scene.Trace.Ray( a, b ).Radius( Size ).IgnoreGameObjectHierarchy( attacker ).WithoutTags( "player", "playercontroller", "npc", "trigger", "playerclip", "projectile", "ragdoll", EnemySoldier.PassableTag ).Run();
			var ahead = trace( from, from + flat * Reach ).EndPosition;
			var ground = trace( ahead, ahead + Vector3.Down * Drop );
			charge._normal = ground.Hit ? ground.Normal : Vector3.Up;
			thing.WorldTransform = new Transform( ground.EndPosition + Vector3.Down * Size, Rotation.LookAt( Vector3.VectorPlaneProject( flat, charge._normal ).Normal, charge._normal ) );
			charge.Rests = true;
		}
		else
		{
			thing.WorldTransform = new Transform( from, Rotation.FromYaw( yaw ) );
			charge._velocity = way * kind.Weapon.ProjectileSpeed + Vector3.Up * kind.Weapon.ProjectileLift;
		}
		thing.Enabled = true;
		thing.NetworkSpawn();
	}

	internal static IEnumerable<Charge> Of( Scene scene, Guid owner, string gun = null ) => scene.GetAllComponents<Charge>().Where( x => x.Owner == owner && !x._done && (gun is null || x.GunName == gun) );

	/// <summary>Take away what someone put there in an earlier life.</summary>
	internal static void Clear( Scene scene, Guid owner )
	{
		foreach ( var charge in Of( scene, owner ).ToArray() ) charge.GameObject.Destroy();
	}

	/// <summary>Set it off in a moment.</summary>
	internal void Trigger( float wait )
	{
		if ( _goes is null || _goes > wait ) _goes = wait;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Look is not { } look ) return;
		if ( _goes is { } goes && goes )
		{
			Explode( look );
			return;
		}
		if ( !Rests ) Fly();
		else if ( IsClaymore && _goes is null && _nextLook )
		{
			_nextLook = 0.05f;
			if ( !SeesSomeone() ) return;
			_goes = Grace;
			Click();
		}
	}

	void Fly()
	{
		_velocity += Vector3.Down * Gravity * Time.Delta;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + _velocity * Time.Delta ).Radius( Size ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _attacker )
			.WithoutTags( "player", "playercontroller", "npc", "trigger", "playerclip", "projectile", "ragdoll", EnemySoldier.PassableTag ).Run();
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return;
		// It sticks to whatever it lands on
		_normal = hit.Normal;
		WorldPosition -= hit.Normal * Size;
		WorldRotation = Rotation.LookAt( Vector3.VectorPlaneProject( WorldRotation.Forward, hit.Normal ) is { Length: > 0.1f } along ? along.Normal : Vector3.VectorPlaneProject( Vector3.Up, hit.Normal ).Normal, hit.Normal );
		Rests = true;
	}

	bool SeesSomeone()
	{
		foreach ( var (thing, velocity) in Scene.GetAllComponents<PlayerController>().Select( x => (x.GameObject, x.Velocity) ).Concat( Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Select( x => (x.GameObject, (x as EnemySoldier)?.State.Velocity ?? new Vector3( Slowest * 2 )) ) ) )
		{
			var way = thing.WorldPosition + Vector3.Up * 32 - WorldPosition;
			if ( way.Length > SeesFar * 1.2f || velocity.Length < Slowest || !Sandbox.Npcs.BaseNpc.IsLiveTarget( thing ) || Vector3.Dot( way, WorldRotation.Forward ) < TooClose || Vector3.Dot( way.Normal, WorldRotation.Forward ) < SeesWide ) continue;
			if ( thing.Root == (_attacker.IsValid() ? _attacker.Root : null) || Match.IsRunning && Match.Current.AreEnemies( Owner, thing ) == false ) continue;
			if ( !Scene.Trace.Ray( WorldPosition + _normal * 6, WorldPosition + way ).WithTag( "world" ).WithoutTags( "playerclip", "trigger" ).Run().Hit ) return true;
		}
		return false;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || _done || damage.Damage < 1 ) return;
		var by = Match.FighterOf( damage.Attacker );
		if ( Match.IsRunning && by != Owner && Match.Current.AreEnemies( Owner, damage.Attacker ) == false ) return;
		// Whoever shoots it is who set it off
		if ( damage.Attacker.IsValid() && by != Owner ) _attacker = damage.Attacker;
		if ( _goes is null )
		{
			bool blast = damage.Tags.Contains( "explosion" );
			(WasShot, WasPierced, WasChained) = (!blast && by != Owner, damage.Tags.Contains( Match.PierceTag ), blast);
			if ( by != Owner && Match.IsRunning ) Match.Current.BrokeCharge( by );
		}
		Trigger( 0.1f );
	}

	void Explode( GunKind look )
	{
		_done = true;
		Blasts.Hurt( look.Weapon.ExplosionRadius, look.Weapon.ExplosionDamage, look.Weapon.ExplosionEdgeDamage, WorldPosition + _normal * 6, GameObject, _attacker, GameObject, float.MaxValue );
		Burst( WorldPosition, _normal );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Click() => Mount?.Sounds?.PlayAt( "claymore_activated", WorldPosition );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount || Look is not { } look ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( look.Weapon.ExplosionSound, "detpack_explo_main", "grenade_explode_default" ), position );
		EffectSystem.Play( Scene, EffectSystem.Has( look.Weapon.ExplosionEffect ) ? look.Weapon.ExplosionEffect : Ground.EffectOf( mount, Ground.Grenade, "concrete" ), position, normal );
	}

	protected override void OnStart()
	{
		var box = AddComponent<BoxCollider>();
		(box.Scale, box.Center) = (new Vector3( ShotReach, ShotReach * 2, ShotReach * 2 ), Vector3.Up * ShotReach);
		if ( !Application.IsDedicatedServer && Look is { } look ) _ = Show( look );
	}

	protected override void OnUpdate()
	{
		if ( _light is not null || !Rests || Application.IsDedicatedServer ) return;
		_light = EffectSystem.PlayOn( Scene, IsClaymore ? Laser : Blink, () => this.IsValid() ? new Transform( WorldPosition + WorldRotation.Up * (IsClaymore ? 9 : 2), WorldRotation ) : null );
	}

	async Task Show( GunKind look )
	{
		if ( (Mount.FindModel( look.Weapon.ProjectileModel ) ?? look.WorldModelPath) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		AddComponent<SkinnedModelRenderer>().Model = model;
	}
}
