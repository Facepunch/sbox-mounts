namespace WorldAtWar;

/// <summary>Something that was thrown and goes off a little later. The host moves it and everyone shows it.</summary>
[Title( "World at War Thrown Grenade" ), Category( "World at War" ), Icon( "egg" )]
public sealed class Grenade : Component
{
	const float Gravity = 800, Size = 1.5f, RestSpeed = 45, QuietSpeed = 60, Floor = 0.7f, BodyBounce = 0.2f;
	/// <summary>Nobody can hurt themselves more than this with one.</summary>
	const float MostSelfDamage = 75;
	const int MostBounces = 3;
	/// <summary>The game's script gives zombies this much on top, and one for each round.</summary>
	const float LeastExtra = 101, MostExtra = 501;
	/// <summary>How far away zombies hear the monkey, and how long it dances before it talks.</summary>
	const float LureRange = 1536, DanceTime = 6.4f;
	/// <summary>What a Molotov leaves: how many fires, how fast they fly apart, how wide they are, and what they do to players who stand in one.</summary>
	const int Fires = 5;
	const float FireSpread = 170, FireWidth = 45, FireStep = 0.5f, FireDamage = 5;
	internal const string Glow = "maps/zombie/fx_zombie_monkey_light", DefaultBlast = "explosions/grenadeexp_default";
	const string Song = "monkey_song", LastWords = "monkey_explo_vox", GlowBone = "origin_animate_jnt";
	internal static string[] Blasts => [DefaultBlast, "explosions/grenadeexp_concrete", "explosions/grenadeexp_dirt", "explosions/grenadeexp_metal", "explosions/grenadeexp_wood", "explosions/grenadeexp_mud", "explosions/grenadeexp_snow"];

	[Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	/// <summary>It lies still.</summary>
	[Sync( SyncFlags.FromHost )] public bool Landed { get; set; }

	GameObject _attacker, _passed;
	Vector3 _velocity, _spin, _normal = Vector3.Up;
	string _ground = "default";
	TimeUntil _fuse, _nextBurn;
	bool _done;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Look => Mount?.GetGun( GunName );

	internal static Grenade Throw( Scene scene, GunKind kind, GameObject attacker, Vector3 from, Vector3 velocity, float fuse )
	{
		var thing = scene.CreateObject( false );
		thing.Name = kind.Title;
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		thing.WorldTransform = new Transform( from, Rotation.FromYaw( velocity.EulerAngles.yaw ) );
		var grenade = thing.AddComponent<Grenade>();
		(grenade.GunName, grenade._attacker, grenade._velocity, grenade._fuse) = (kind.Id, attacker, velocity, fuse);
		grenade._spin = kind.Weapon.Spins && kind.Gear != Gear.Fire ? Vector3.Random * 700 : Vector3.Zero;
		thing.Enabled = true;
		thing.NetworkSpawn();
		return grenade;
	}

	/// <summary>What zombies there go for instead of players, or null.</summary>
	internal static Grenade LureFor( Scene scene, Vector3 place ) => scene.GetAllComponents<Grenade>()
		.Where( x => x.Landed && x.Look is { Gear: Gear.Monkey } && x.WorldPosition.Distance( place ) < LureRange ).MinBy( x => x.WorldPosition.DistanceSquared( place ) );

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Look is not { } look ) return;
		if ( _fuse )
		{
			if ( look.Gear != Gear.Fire ) Explode( look );
			else GameObject.Destroy();
			return;
		}
		if ( !Landed ) Fly( look );
		else if ( look.Gear == Gear.Fire ) Burn();
	}

	void Fly( GunKind look )
	{
		_velocity += Vector3.Down * Gravity * Time.Delta;
		WorldRotation *= Rotation.From( _spin.x * Time.Delta, _spin.y * Time.Delta, _spin.z * Time.Delta );
		float left = Time.Delta;
		for ( int i = 0; i < MostBounces && left > 0 && !Landed && !_done; i++ )
		{
			var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + _velocity * left ).Radius( Size ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _attacker ).IgnoreGameObjectHierarchy( _passed )
				.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile", WarZombie.PassableTag );
			// Fire falls past everyone
			var hit = (look.Gear == Gear.Fire ? trace.IgnoreDynamic().IgnoreKeyframed() : trace.UseHitboxes()).Run();
			if ( hit.StartedSolid )
			{
				if ( look.Gear == Gear.Molotov ) Explode( look );
				else Land( look );
				return;
			}
			WorldPosition = hit.EndPosition;
			if ( !hit.Hit ) return;
			WorldPosition += hit.Normal * 0.1f;
			left *= 1 - hit.Fraction;
			Touch( look, hit );
		}
	}

	void Touch( GunKind look, SceneTraceResult hit )
	{
		bool flesh = GunHit.IsFlesh( hit.GameObject, hit.Surface );
		if ( !flesh ) (_ground, _normal) = (GroundOf( hit.Surface ), hit.Normal);
		if ( look.Gear == Gear.Fire )
		{
			Land( look );
			return;
		}
		if ( look.Weapon.BreaksOnTouch )
		{
			Strike( look, hit );
			Explode( look );
			return;
		}
		float speed = _velocity.Length, straight = speed > 0 ? Math.Clamp( -Vector3.Dot( _velocity, hit.Normal ) / speed, 0, 1 ) : 1;
		// It loses more the straighter it hits
		_velocity = Vector3.Reflect( _velocity, hit.Normal ) * (flesh ? BodyBounce : MathX.Lerp( BounceOn( look.Weapon.BounceAlong ), BounceOn( look.Weapon.BounceStraight ), straight ));
		_spin *= 0.6f;
		if ( flesh ) _passed = hit.GameObject.Root;
		if ( speed > QuietSpeed ) Clink( flesh ? "flesh" : _ground );
		if ( !flesh && hit.Normal.z > Floor && _velocity.Length < RestSpeed ) Land( look );
	}

	/// <summary>How much speed the ground leaves. The game has nothing for ground that isn't made of anything.</summary>
	float BounceOn( float[] table )
	{
		int at = Array.IndexOf( Formats.ZoneWeapon.Grounds, _ground );
		if ( at <= 0 || at >= table.Length || table[at] <= 0 ) at = Array.IndexOf( Formats.ZoneWeapon.Grounds, "concrete" );
		return at < table.Length ? table[at] : 0.4f;
	}

	void Land( GunKind look )
	{
		_velocity = Vector3.Zero;
		Landed = true;
		// Its time only starts now
		if ( look.Gear == Gear.Monkey ) _fuse = look.Weapon.FuseTime;
	}

	/// <summary>A bottle also hurts by itself.</summary>
	void Strike( GunKind look, SceneTraceResult hit )
	{
		if ( look.Weapon.Damage <= 0 || !hit.GameObject.IsValid() ) return;
		var damage = new DamageInfo { Damage = look.Weapon.Damage, Attacker = _attacker, Weapon = GameObject, Hitbox = hit.Hitbox, Origin = WorldPosition - _velocity.Normal * 32, Position = hit.HitPosition };
		damage.Tags.Add( "blunt" );
		hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	internal bool IsMonkey => Look is { Gear: Gear.Monkey };

	void Explode( GunKind look )
	{
		_done = true;
		var gun = look.Weapon;
		bool burns = look.Gear == Gear.Molotov;
		WorldAtWar.Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, WorldPosition + _normal * 2, GameObject, _attacker, GameObject, MostSelfDamage, burns ? 0 : Game.Random.Float( LeastExtra, MostExtra ), burns );
		Burst( WorldPosition, _normal, _ground );
		if ( burns && Mount?.GetGun( GunKind.FireId ) is { } fire )
			for ( int i = 0; i < Fires; i++ )
				Throw( Scene, fire, _attacker, WorldPosition + _normal * 6, _normal * 120 + Rotation.FromYaw( (i + Game.Random.Float( 0.6f )) * 360 / Fires ).Forward * Game.Random.Float( 0.4f, 1 ) * FireSpread, fire.Weapon.FuseTime );
		GameObject.Destroy();
	}

	/// <summary>Set whoever walks through on fire.</summary>
	void Burn()
	{
		if ( !_nextBurn ) return;
		_nextBurn = FireStep;
		foreach ( var zombie in Scene.GetAllComponents<WarZombie>().Where( x => x.CanSuffer && IsIn( x.WorldPosition ) ).ToArray() ) zombie.Burn( _attacker, GameObject );
		foreach ( var player in Scene.GetAllComponents<PlayerController>().Where( x => IsIn( x.WorldPosition ) ).ToArray() )
		{
			var damage = new DamageInfo { Damage = FireDamage, Attacker = _attacker, Weapon = GameObject, Origin = WorldPosition, Position = player.WorldPosition };
			damage.Tags.Add( "burn" );
			player.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		}

		bool IsIn( Vector3 place ) => place.WithZ( 0 ).Distance( WorldPosition.WithZ( 0 ) ) < FireWidth && MathF.Abs( place.z - WorldPosition.z ) < 40;
	}

	/// <summary>The game's word for what something is made of.</summary>
	internal static string GroundOf( Surface surface )
	{
		var name = surface?.ResourceName ?? "";
		foreach ( var ground in new[] { "concrete", "metal", "wood", "dirt", "grass", "gravel", "glass", "sand", "mud", "snow", "water", "carpet", "plaster", "plastic", "brick", "rock", "rubber" } )
			if ( name.Contains( ground, StringComparison.OrdinalIgnoreCase ) ) return ground;
		return "default";
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Clink( string ground )
	{
		if ( Mount?.Sounds is not { } sounds || Look is not { } look ) return;
		var start = look.Gear == Gear.Monkey ? "monkey_land_" : "grenade_bounce_";
		if ( sounds.FirstOf( start + ground, start + "default" ) is { } sound ) sounds.PlayAt( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Look is not { } look || Mount is not { } mount ) return;
		if ( look.Gear == Gear.Molotov ) mount.Sounds.PlayAt( "weap_molotov_impact", position );
		else mount.Sounds.PlayBurst( look.Weapon.ExplosionSound, ground, position );
		var effect = new[] { look.Weapon.ExplosionEffect, $"explosions/grenadeexp_{ground}", DefaultBlast }.FirstOrDefault( EffectSystem.Has );
		if ( effect is null || EffectSystem.Play( Scene, effect, position, normal ) is null ) BlastEffect.Show( Scene, position, normal, null );
	}

	// What everyone sees and hears

	SkinnedModelRenderer _shape;
	SoundHandle _song;
	TimeSince _sinceLanded;
	bool _dances, _spoke;
	int _cue, _turn;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Look is not { } look ) return;
		if ( look.Gear == Gear.Fire )
		{
			// What it is when it "explodes" is what burns
			EffectSystem.PlayOn( Scene, look.Weapon.ExplosionEffect, () => this.IsValid() ? new Transform( WorldPosition ) : null );
			return;
		}
		EffectSystem.PlayOn( Scene, look.Weapon.TrailEffect, () => !this.IsValid() ? null : _shape.IsValid() && _shape.TryGetBoneTransform( "tag_fx", out var end ) ? end.WithScale( 1 ) : WorldTransform.WithScale( 1 ) );
		_ = Show( look );
	}

	async Task Show( GunKind look )
	{
		var rig = look.Gear == Gear.Monkey ? Mount?.Monkey : null;
		var graph = rig is null ? null : await ClipGraph.LoadPreparedAsync( rig.GraphPath );
		if ( Mount?.FindModel( look.Weapon.ProjectileModel ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		var place = new GameObject( GameObject, true, "Shape" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		// The monkey stands on its feet
		if ( rig is not null ) place.LocalPosition = Vector3.Down * Size;
		_shape = place.AddComponent<SkinnedModelRenderer>();
		_shape.Model = model;
		if ( graph is null ) return;
		_shape.UseAnimGraph = true;
		_shape.Animation.Graph = graph;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Landed || Look is not { Gear: Gear.Monkey } || Mount is not { Monkey: { } rig, Sounds: { } sounds } ) return;
		if ( !_dances )
		{
			_dances = true;
			_sinceLanded = 0;
			_song = sounds.Play( Song, GameObject, Vector3.Up * 10 );
			EffectSystem.PlayOn( Scene, Glow, () => _shape.IsValid() && _shape.TryGetBoneTransform( GlowBone, out var bone ) ? bone.WithScale( 1 ) : null );
		}
		if ( _sinceLanded > DanceTime )
		{
			if ( _spoke ) return;
			_spoke = true;
			sounds.Play( LastWords, GameObject, Vector3.Up * 10 );
			return;
		}
		float time = _sinceLanded - _turn * rig.Length;
		while ( _cue < rig.Cues.Length && time >= rig.Cues[_cue].Time ) sounds.Play( rig.Cues[_cue++].Sound, GameObject, Vector3.Up * 10 );
		if ( time >= rig.Length ) (_turn, _cue) = (_turn + 1, 0);
		if ( !_shape.IsValid() || !_shape.Animation.IsValid ) return;
		_shape.Animation.Parameters.Set( ClipGraph.State, rig.Clip );
		_shape.Animation.Parameters.Set( ClipGraph.TimeOf( rig.Clip ), Math.Clamp( time / rig.Length, 0, 1 ) );
	}

	protected override void OnDestroy() => _song?.Stop();
}
