namespace BlackOps2;

/// <summary>Something that was thrown and goes off a little later. The host moves it and everyone shows it.</summary>
[Title( "Black Ops II Grenade" ), Category( "Black Ops II" ), Icon( "egg" )]
public sealed class Grenade : Component
{
	const float Gravity = 800, Size = 1.5f, MonkeySize = 3, RestSpeed = 45, QuietSpeed = 60, Floor = 0.7f, BodyBounce = 0.2f;
	/// <summary>In the game nobody can hurt themselves more than this with one.</summary>
	const float MostSelfDamage = 75;
	const int MostBounces = 3;
	/// <summary>How far away zombies hear the monkey, and how long before the end it knows.</summary>
	const float LureRange = 1536, ScreamTime = 1.5f;
	const string Sticks = "wpn_semtex_alert", Song = "zmb_monkey_song", Scream = "zmb_vox_monkey_scream", Glow = "maps/zombie/fx_zombie_monkey_light", GlowBone = "origin_animate_jnt";

	public Throwable Kind { get => (Throwable)SentKind; set => SentKind = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentKind { get; set; }
	/// <summary>It lies still.</summary>
	[Sync( SyncFlags.FromHost )] public bool Landed { get; set; }

	GameObject _attacker, _passed, _host;
	Zombie _carrier;
	string _bone;
	Transform _hold;
	Vector3 _velocity, _spin, _normal = Vector3.Up;
	string _ground = "default";
	TimeUntil _fuse;
	bool _done, _stuck;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	GunKind Look => Mount?.GetBlade( Throwables.NameOf( Kind ) );
	float Radius => Kind == Throwable.Monkey ? MonkeySize : Size;

	internal static Grenade Throw( Scene scene, Throwable kind, GameObject attacker, Vector3 from, Vector3 velocity, float fuse )
	{
		var thing = scene.CreateObject( false );
		thing.Name = kind.ToString();
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.Tags.Add( "projectile" );
		thing.WorldTransform = new Transform( from, Rotation.FromYaw( velocity.EulerAngles.yaw ) );
		var grenade = thing.AddComponent<Grenade>();
		(grenade.Kind, grenade._attacker, grenade._velocity, grenade._fuse) = (kind, attacker, velocity, fuse);
		grenade._spin = kind == Throwable.Monkey ? Vector3.Zero : Vector3.Random * 700;
		thing.Enabled = true;
		thing.NetworkSpawn();
		return grenade;
	}

	/// <summary>What zombies there go for instead of players, or null.</summary>
	internal static Grenade LureFor( Scene scene, Vector3 place ) => scene.GetAllComponents<Grenade>()
		.Where( x => x.Kind == Throwable.Monkey && x.Landed && x.WorldPosition.Distance( place ) < LureRange ).MinBy( x => x.WorldPosition.DistanceSquared( place ) );

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _done || Look is not { } look ) return;
		if ( _fuse )
		{
			Explode( look );
			return;
		}
		if ( _stuck ) Hold();
		else if ( !Landed ) Fly( look );
	}

	void Fly( GunKind look )
	{
		_velocity += Vector3.Down * Gravity * Time.Delta;
		WorldRotation *= Rotation.From( _spin.x * Time.Delta, _spin.y * Time.Delta, _spin.z * Time.Delta );
		float left = Time.Delta;
		for ( int i = 0; i < MostBounces && left > 0 && !_stuck && !Landed; i++ )
		{
			var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + _velocity * left ).Radius( Radius ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( _attacker ).IgnoreGameObjectHierarchy( _passed )
				.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile", Zombie.PassableTag ).UseHitboxes().Run();
			if ( hit.StartedSolid )
			{
				Land();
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
		if ( look.Weapon.Sticks )
		{
			Stick( hit );
			return;
		}
		float speed = _velocity.Length, straight = speed > 0 ? Math.Clamp( -Vector3.Dot( _velocity, hit.Normal ) / speed, 0, 1 ) : 1;
		// It loses more the straighter it hits
		_velocity = Vector3.Reflect( _velocity, hit.Normal ) * (flesh ? BodyBounce : MathX.Lerp( look.Weapon.Bounce.Along, look.Weapon.Bounce.Straight, straight ));
		_spin *= 0.6f;
		if ( flesh ) _passed = hit.GameObject.Root;
		else (_ground, _normal) = (GroundOf( hit.Surface ), hit.Normal);
		if ( speed > QuietSpeed ) Clink( flesh ? "flesh" : _ground );
		if ( !flesh && hit.Normal.z > Floor && _velocity.Length < RestSpeed ) Land();
	}

	void Land()
	{
		_velocity = Vector3.Zero;
		Landed = true;
	}

	void Stick( SceneTraceResult hit )
	{
		_stuck = true;
		_velocity = Vector3.Zero;
		(_ground, _normal) = (GroundOf( hit.Surface ), hit.Normal);
		_host = hit.GameObject;
		_carrier = _host.IsValid() ? _host.GetComponentInParent<Zombie>() : null;
		_bone = hit.Hitbox?.Bone?.Name;
		if ( Anchor() is { } anchor ) _hold = anchor.ToLocal( WorldTransform.WithScale( 1 ) );
		Beep();
	}

	/// <summary>What it sticks to, or null when that's gone.</summary>
	Transform? Anchor()
	{
		if ( !_host.IsValid() || _carrier is { IsValid: false } ) return null;
		if ( _carrier is not null && _bone is not null && _carrier.Renderer.IsValid() && _carrier.Renderer.TryGetBoneTransform( _bone, out var bone ) ) return bone.WithScale( 1 );
		return _host.WorldTransform.WithScale( 1 );
	}

	void Hold()
	{
		if ( Anchor() is { } anchor )
		{
			var place = anchor.ToWorld( _hold );
			(WorldPosition, WorldRotation) = (place.Position, place.Rotation);
			return;
		}
		// The zombie it was on is dead
		_stuck = false;
		_host = null;
		_carrier = null;
	}

	void Explode( GunKind look )
	{
		_done = true;
		Blasts.Hurt( look.Weapon, GameObject, _attacker, GameObject, MostSelfDamage );
		Burst( WorldPosition, _normal, _ground );
		GameObject.Destroy();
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
		if ( Mount?.Sounds is not { } sounds ) return;
		var start = Kind == Throwable.Monkey ? "zmb_monkey_land_" : "wpn_grenade_bounce_";
		if ( sounds.FirstOf( start + ground, start + "default" ) is { } sound ) sounds.PlayAt( sound, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Beep() => Mount?.Sounds?.Play( Sticks, GameObject, Vector3.Zero );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Burst( Vector3 position, Vector3 normal, string ground )
	{
		if ( Look is { } look ) ShowBlast( Scene, look, position, normal, ground );
	}

	internal static void ShowBlast( Scene scene, GunKind look, Vector3 position, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		mount.Sounds.PlayAt( mount.Sounds.FirstOf( look.Weapon.ExplosionSound, "wpn_grenade_explode" ), position );
		var effect = new[] { look.Weapon.ExplosionEffect, $"explosions/fx_grenadeexp_{ground}", DefaultBlast }.FirstOrDefault( EffectSystem.Has );
		if ( effect is null || EffectSystem.Play( scene, effect, position, normal ) is null ) BlastEffect.Show( scene, position, normal, null );
	}

	const string DefaultBlast = "explosions/fx_grenadeexp_default";

	// What everyone sees and hears

	SkinnedModelRenderer _shape;
	SoundHandle _song;
	TimeSince _sinceLanded;
	bool _dances, _screamed;
	int _cue, _turn;

	/// <summary>Have the pictures of its explosion ready.</summary>
	internal static void Prepare( GunKind look )
	{
		if ( Mount?.Pictures is not { } pictures ) return;
		foreach ( var effect in new[] { look.Weapon.ExplosionEffect, look.Weapon.TrailEffect, DefaultBlast, "explosions/fx_grenadeexp_concrete", Glow } ) pictures.Prepare( effect );
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Look is not { } look ) return;
		EffectSystem.PlayOn( Scene, look.Weapon.TrailEffect, () => this.IsValid() && !Landed ? WorldTransform.WithScale( 1 ) : null );
		_ = Show( look );
	}

	async Task Show( GunKind look )
	{
		var rig = Kind == Throwable.Monkey ? Mount?.Monkey : null;
		var graph = rig is null ? null : await ClipGraph.LoadPreparedAsync( rig.GraphPath );
		if ( Mount?.FindModel( look.Weapon.ProjectileModel ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return;
		var place = new GameObject( GameObject, true, "Shape" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		// The monkey stands on its feet
		if ( rig is not null ) place.LocalPosition = Vector3.Down * MonkeySize;
		_shape = place.AddComponent<SkinnedModelRenderer>();
		_shape.Model = model;
		if ( graph is null ) return;
		_shape.UseAnimGraph = true;
		_shape.Animation.Graph = graph;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Kind != Throwable.Monkey || !Landed || Mount is not { Monkey: { } rig, Sounds: { } sounds } || Look is not { } look ) return;
		if ( !_dances )
		{
			_dances = true;
			_sinceLanded = 0;
			_song = sounds.Play( Song, GameObject, Vector3.Up * 10 );
			EffectSystem.PlayOn( Scene, Glow, () => _shape.IsValid() && _shape.TryGetBoneTransform( GlowBone, out var bone ) ? bone.WithScale( 1 ) : null );
		}
		float time = _sinceLanded - _turn * rig.Length;
		while ( _cue < rig.Cues.Length && time >= rig.Cues[_cue].Time ) sounds.Play( rig.Cues[_cue++].Sound, GameObject, Vector3.Up * 10 );
		if ( time >= rig.Length ) (_turn, _cue) = (_turn + 1, 0);
		if ( !_screamed && _sinceLanded > look.Weapon.FuseTime - ScreamTime - FlightTime )
		{
			_screamed = true;
			sounds.Play( Scream, GameObject, Vector3.Up * 10 );
		}
		if ( !_shape.IsValid() || !_shape.Animation.IsValid ) return;
		_shape.Animation.Parameters.Set( ClipGraph.State, rig.Clip );
		_shape.Animation.Parameters.Set( ClipGraph.TimeOf( rig.Clip ), Math.Clamp( time / rig.Length, 0, 1 ) );
	}

	/// <summary>About how long it takes to come down, which only the host knows.</summary>
	const float FlightTime = 1;

	protected override void OnDestroy() => _song?.Stop();
}
