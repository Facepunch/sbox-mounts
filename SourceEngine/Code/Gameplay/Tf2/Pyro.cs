using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Pyro's Flame Thrower, from tf_weapon_flamethrower. Holding fire sends out a flame every 0.04 seconds at 2300 units a
/// second for about 350 units, using 14 ammo a second from 200. Each flame hurts each enemy it touches once, for 6.8
/// (170 a second) close up falling to half at the end of its reach, and sets them on fire. The secondary attack is the
/// airblast: 20 ammo, once every 0.75 seconds. It throws enemy projectiles back as the Pyro's own mini-crits, shoves
/// enemies away and puts out burning teammates.
/// </summary>
[Title( "Flame Thrower" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Flamethrower : Weapon
{
	internal static readonly Tf2WeaponProfile Profile = Tf2WeaponProfile.For( "tf_weapon_flamethrower" );
	const float FlameInterval = 0.04f, FlameSpeed = 2300, FlameLife = 0.152f, FlameDamage = 170 * FlameInterval;
	const float AmmoPerSecond = 14, AirblastCost = 20, AirblastDelay = 0.75f, AirblastPush = 600, AirblastReach = 128;
	const int Reserve = 200;

	[Sync( SyncFlags.FromHost )] public bool Firing { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool CritFiring { get; private set; }

	sealed class Flame
	{
		public Vector3 Position, Velocity;
		public float Age;
		public Tf2Crit Crit;
		public readonly HashSet<GameObject> Hit = new();
	}

	readonly List<Flame> _flames = new();
	bool _wantFire, _hostWantFire, _reserveGiven;
	float _ammoDebt, _emitDebt;
	TimeUntil _nextAirblast;
	Tf2Crit _streamCrit;
	TimeUntil _critReroll;

	// Client-side effects.
	GameObject _particle;
	bool _particleCrit;
	SoundHandle _loop, _pilot;
	bool _loopCrit, _wasFiring;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Flamethrower>( 0, "flamethrower", "Flame Thrower", "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl",
			"models/weapons/c_models/c_pyro_arms.mdl", w =>
			{
				w.DisplayName = "Flame Thrower";
				w.HoldType = "smg";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_flamethrower" );
				w.UsesClips = false;
				w.UsableByNpcs = false;
			}, v =>
			{
				v.ReplaceHands = false;
				v.FieldOfView = 54;
				v.Idle = "ft_idle";
				v.Draw = "ft_draw";
				v.Fire = "ft_fire";
				v.SecondaryFire = "ft_alt_fire";
				Tf2CModel.Attach( v, "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl" );
			} );

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, Reserve );
	}

	int AmmoLeft => Owner.IsValid() && Owner.GameObject.GetComponent<BaseInventoryComponent>() is { } inv && PrimaryAmmoType is not null ? inv.GetAmmo( PrimaryAmmoType ) : 0;

	void TakeAmmo( int amount )
	{
		if ( Owner?.GameObject.GetComponent<BaseInventoryComponent>() is { } inv && PrimaryAmmoType is not null ) inv.TakeAmmo( PrimaryAmmoType, amount );
	}

	protected override void OnControl()
	{
		if ( !HasOwner ) return;
		var want = Input.Down( "attack1" ) && !IsDeploying;
		if ( want != _wantFire )
		{
			_wantFire = want;
			SetFiring( want );
		}
		if ( Input.Pressed( "attack2" ) && !IsDeploying ) Airblast();
	}

	[Rpc.Host]
	void SetFiring( bool on ) => _hostWantFire = on;

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost ) return;
		var dt = Time.Delta;
		var firing = _hostWantFire && HasOwner && IsActive && AmmoLeft > 0 && _nextAirblast <= 0;
		if ( firing != Firing ) Firing = firing;
		if ( firing )
		{
			// TF2 rolls a flamethrower's crit as a stream: a check each second for a two-second run of crits.
			if ( _critReroll <= 0 )
			{
				_streamCrit = Tf2Damage.RollCrit( Owner.GameObject, Profile );
				_critReroll = _streamCrit != Tf2Crit.None ? 2 : 1;
			}
			CritFiring = _streamCrit != Tf2Crit.None;
			_ammoDebt += AmmoPerSecond * dt;
			if ( _ammoDebt >= 1 )
			{
				var whole = (int)_ammoDebt;
				_ammoDebt -= whole;
				TakeAmmo( whole );
			}
			_emitDebt += dt;
			while ( _emitDebt >= FlameInterval )
			{
				_emitDebt -= FlameInterval;
				Emit();
			}
		}
		else
		{
			_emitDebt = 0;
			if ( CritFiring ) CritFiring = false;
		}
		SimulateFlames( dt );
	}

	void Emit()
	{
		var eye = Owner.EyeTransform;
		var aim = eye.Rotation;
		// Flames start just ahead of the Pyro (inside walls they start at the eyes), and carry the Pyro's own movement.
		var start = eye.Position + aim * new Vector3( 16, -12, -12 );
		var blocked = Scene.Trace.Ray( eye.Position, start ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "projectile", "player" ).Run();
		if ( blocked.Hit ) start = eye.Position;
		var spread = Rotation.From( new Angles( Game.Random.Float( -2, 2 ), Game.Random.Float( -2, 2 ), 0 ) );
		_flames.Add( new Flame { Position = start, Velocity = (aim * spread).Forward * FlameSpeed + Owner.Velocity, Crit = _streamCrit } );
	}

	void SimulateFlames( float dt )
	{
		for ( var i = _flames.Count - 1; i >= 0; i-- )
		{
			var flame = _flames[i];
			flame.Age += dt;
			var from = flame.Position;
			var to = from + flame.Velocity * dt;
			// Flames grow as they travel.
			var radius = float.Lerp( 8, 32, flame.Age / FlameLife );
			var wall = Scene.Trace.Ray( from, to ).Radius( 4 ).WithoutTags( "trigger", "projectile", "player", "npc", "debris" )
				.IgnoreGameObjectHierarchy( Owner?.GameObject ).Run();
			flame.Position = wall.Hit ? wall.EndPosition : to;
			foreach ( var hit in Scene.FindInPhysics( new Sphere( flame.Position, radius ) ) )
			{
				if ( !Tf2Blast.IsCharacter( hit ) ) continue;
				var victim = Victim( hit );
				if ( victim is null || flame.Hit.Contains( victim ) || Owner.IsValid() && victim == Owner.GameObject ) continue;
				if ( Tf2Medigun.IsTeammate( Owner?.GameObject, victim ) ) continue;
				flame.Hit.Add( victim );
				Burn( victim, flame );
			}
			if ( wall.Hit || flame.Age >= FlameLife ) _flames.RemoveAt( i );
		}
	}

	static GameObject Victim( GameObject hit ) =>
		hit.GetComponentInParent<PlayerController>()?.GameObject ?? (hit.GetComponentInParent<Component.IDamageable>() as Component)?.GameObject;

	void Burn( GameObject victim, Flame flame )
	{
		var falloff = float.Lerp( 1, 0.5f, Math.Clamp( flame.Age / FlameLife, 0, 1 ) );
		var damage = FlameDamage * falloff * flame.Crit switch { Tf2Crit.Full => 3, Tf2Crit.Mini => 1.35f, _ => 1 };
		var info = new DamageInfo { Damage = damage, Position = Tf2Medigun.CenterOf( victim ), Attacker = Owner?.GameObject, Weapon = GameObject };
		info.Tags.Add( "burn" );
		foreach ( var tag in Tf2Damage.Tags( flame.Crit ) ) info.Tags.Add( tag );
		foreach ( var damageable in victim.GetComponents<Component.IDamageable>() ) damageable.OnDamage( info );
		Tf2Damage.RecordDamage( Owner?.GameObject, damage, flame.Crit );
		Tf2Conditions.Ignite( victim, Owner?.GameObject, this, 0.12f );
	}

	[Rpc.Host]
	void Airblast()
	{
		if ( !HasOwner || !IsActive || _nextAirblast > 0 || AmmoLeft < AirblastCost ) return;
		_nextAirblast = AirblastDelay;
		TakeAmmo( (int)AirblastCost );
		var eye = Owner.EyeTransform;
		var forward = eye.Rotation.Forward;
		var center = eye.Position + forward * AirblastReach;
		AirblastEffects();

		// Where the Pyro is aiming, for reflected projectiles.
		var aim = Scene.Trace.Ray( eye.Position, eye.Position + forward * 8192 ).IgnoreGameObjectHierarchy( Owner.GameObject )
			.WithoutTags( "trigger", "projectile" ).Run().EndPosition;
		var box = new BBox( center - AirblastReach, center + AirblastReach );

		foreach ( var projectile in Scene.GetAllComponents<Projectile>().ToList() )
		{
			if ( !projectile.IsValid() || !box.Contains( projectile.WorldPosition ) || projectile.Attacker == Owner.GameObject ) continue;
			if ( projectile.Attacker.IsValid() && Tf2Medigun.IsTeammate( Owner.GameObject, projectile.Attacker ) ) continue;
			if ( projectile is Tf2Pipe { Sticky: true } sticky )
			{
				// Stickybombs are pushed away rather than taken over.
				sticky.Velocity = forward * 500;
				continue;
			}
			var speed = MathF.Max( projectile.Velocity.Length, 1000 );
			projectile.Velocity = (aim - projectile.WorldPosition).Normal * speed;
			projectile.WorldRotation = Rotation.LookAt( projectile.Velocity );
			projectile.Attacker = Owner.GameObject;
			projectile.LaunchIgnoreRoot = Owner.GameObject;
			projectile.Weapon = this;
			if ( projectile is Tf2Rocket rocket && rocket.Crit == Tf2Crit.None ) rocket.Crit = Tf2Crit.Mini;
			if ( projectile is Tf2Pipe pipe && pipe.Crit == Tf2Crit.None ) pipe.Crit = Tf2Crit.Mini;
			DeflectSound( projectile.WorldPosition );
		}

		foreach ( var target in Scene.FindInPhysics( box ).Select( Victim ).Where( x => x.IsValid() ).Distinct().ToList() )
		{
			if ( target == Owner.GameObject ) continue;
			var player = target.GetComponent<PlayerController>();
			var targetCenter = Tf2Medigun.CenterOf( target );
			var sight = Scene.Trace.Ray( eye.Position, targetCenter ).IgnoreGameObjectHierarchy( Owner.GameObject ).IgnoreGameObjectHierarchy( target )
				.WithoutTags( "trigger", "projectile", "player", "npc", "debris" ).Run();
			if ( sight.Hit ) continue;
			if ( Tf2Medigun.IsTeammate( Owner.GameObject, target ) )
			{
				if ( Tf2Conditions.IsBurning( target ) ) Tf2Conditions.Extinguish( target );
				continue;
			}
			if ( !player.IsValid() ) continue;
			// TF2's airblast shoves along the aim, with at least a little lift off the ground.
			var push = forward * AirblastPush;
			if ( player.IsOnGround && push.z < 100 ) push = push.WithZ( 100 );
			Tf2Blast.Shove( player, push );
			ImpactSound( target.WorldPosition );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void AirblastEffects()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Sounds.Sound( "Weapon_FlameThrower.AirBurstAttack", "tf2" ) is { } sound ) GameObject.PlaySound( sound );
		var origin = NozzlePosition();
		var forward = Owner.IsValid() ? Owner.EyeTransform.Rotation : WorldRotation;
		MountedEffects.Spawn( "pyro_blast", new Transform( origin, forward ), "tf2" );
		(WeaponModel as SourceViewModel)?.PlayMeleeSwing( "ft_alt_fire" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void DeflectSound( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Weapon_FlameThrower.AirBurstAttackDeflect", "tf2" ) is { } sound ) Sound.Play( sound, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ImpactSound( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "TFPlayer.AirBlastImpact", "tf2" ) is { } sound ) Sound.Play( sound, position );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		var active = HasOwner && IsActive;
		var firing = active && Firing;
		UpdateSounds( active, firing );
		UpdateParticle( firing );
		if ( firing != _wasFiring && WeaponModel is SourceViewModel view ) view.PlaySequence( firing ? "ft_fire" : "ft_idle" );
		_wasFiring = firing;
	}

	void UpdateSounds( bool active, bool firing )
	{
		if ( active && !(_pilot is not null) && Sounds.Sound( "Weapon_FlameThrower.PilotLoop", "tf2" ) is { } pilot ) _pilot = GameObject.PlaySound( pilot );
		if ( !active && (_pilot is not null) )
		{
			_pilot?.Stop( 0.1f );
			_pilot = default;
		}
		var crit = CritFiring;
		if ( firing && (!(_loop is not null) || _loopCrit != crit) )
		{
			var starting = !(_loop is not null);
			_loop?.Stop( 0.05f );
			if ( starting && Sounds.Sound( "Weapon_FlameThrower.FireStart", "tf2" ) is { } start ) GameObject.PlaySound( start );
			var name = crit ? "Weapon_FlameThrower.FireLoopCrit" : "Weapon_FlameThrower.FireLoop";
			if ( Sounds.Sound( name, "tf2" ) is { } loop ) _loop = GameObject.PlaySound( loop );
			_loopCrit = crit;
		}
		else if ( !firing && (_loop is not null) )
		{
			_loop?.Stop( 0.1f );
			_loop = default;
			if ( Sounds.Sound( "Weapon_FlameThrower.FireEnd", "tf2" ) is { } end ) GameObject.PlaySound( end );
		}
	}

	void UpdateParticle( bool firing )
	{
		var crit = CritFiring;
		if ( firing && (!_particle.IsValid() || _particleCrit != crit) )
		{
			_particle?.Destroy();
			var blue = Owner.IsValid() && Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
			var name = crit ? (blue ? "flamethrower_crit_blue" : "flamethrower_crit_red") : blue ? "flamethrower_blue" : "flamethrower";
			_particle = MountedEffects.Spawn( name, new Transform( NozzlePosition() ), "tf2" );
			_particleCrit = crit;
		}
		else if ( !firing && _particle.IsValid() )
		{
			// The flames already out keep burning for a moment; the emitters stop so no new ones follow.
			foreach ( var emitter in _particle.GetComponentsInChildren<ParticleEmitter>( true ) ) emitter.Enabled = false;
			_particle.SetParent( null, true );
			DestroyLater( _particle, 1 );
			_particle = null;
		}
		if ( _particle.IsValid() )
		{
			// The flames come from the nozzle, pointing where the Pyro aims.
			_particle.WorldPosition = NozzlePosition();
			_particle.WorldRotation = Owner.IsValid() ? Owner.EyeTransform.Rotation : WorldRotation;
		}
	}

	static async void DestroyLater( GameObject effect, float seconds )
	{
		await GameTask.DelaySeconds( seconds );
		if ( effect.IsValid() ) effect.Destroy();
	}

	/// <summary>Whether any flame from a Flame Thrower is within <paramref name="radius"/> of <paramref name="position"/>. Host only.</summary>
	internal static bool FlameNear( Scene scene, Vector3 position, float radius ) =>
		scene.GetAllComponents<Tf2Flamethrower>().Any( x => x._flames.Any( f => f.Position.Distance( position ) < radius ) );

	/// <summary>The nozzle: the c_model's muzzle in first person, else the world model's.</summary>
	Vector3 NozzlePosition()
	{
		return Tf2CModel.MuzzleOf( this ) ?? Projectile.LaunchOrigin( this );
	}

	protected override void OnDisabled()
	{
		_particle?.Destroy();
		_particle = null;
		_loop?.Stop( 0.05f );
		_loop = default;
		_pilot?.Stop( 0.05f );
		_pilot = default;
		_flames.Clear();
		_hostWantFire = _wantFire = false;
		base.OnDisabled();
	}
}
