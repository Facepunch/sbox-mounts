using System;
using Sandbox.Npcs;

namespace Descent;

// obj_vj_descent_source_projectile and obj_vj_descent_proximity_mine.
public sealed partial class DescentLevel
{
	// A level component can load another mine in the same scene. Capture
	// the root ID, not its geometry, so delayed shots cannot cross that boundary.
	internal Guid ShotGeneration => _root.IsValid() ? _root.Id : Guid.Empty;

	// GAMESEQ.C clear_transient_objects(0). Delete without impact. The scene
	// may also contain unrelated Sandbox shots or another loaded level.
	internal void ClearTransientShots()
	{
		if ( !Networking.IsHost || !_root.IsValid() ) return;
		var state = Scene.GetComponent<RobotSceneState>();
		if ( !state.IsValid() ) return;
		var life = new DescentShot.Lifetime( this, ShotGeneration );
		for ( int i = state.Shots.Count - 1; i >= 0; i-- )
		{
			var shot = state.Shots[i];
			if ( shot.IsValid() ) shot.DiscardTransient( life );
		}

		// Preserve the original order and deadlines of every other split.
		for ( int n = state.Splits.Count; n > 0; n-- )
		{
			var split = state.Splits.Dequeue();
			if ( split.Life != life ) state.Splits.Enqueue( split );
		}
	}
}

public sealed partial class DescentRobot
{
	internal DescentLevel MineOwner => _mine;
}

public sealed class DescentShot : Component, Component.IDamageable
{
	[Property] public int WeaponIndex { get; set; }
	[Property] public int Difficulty { get; set; }
	[Property] public DescentRobot OwnerRobot { get; set; }
	internal Vector3 Speed;
	internal GameObject DirectTarget;
	internal PigFile.Weapon Profile => GameMount.Current.Pig.Weapons[WeaponIndex];
	GameObject _target, _passed;
	float _born, _radius;
	[Sync] internal float Expires { get; private set; }
	bool _queued;
	int _scan;
	bool _finished;
	bool _sweepReady;
	SceneTrace _sweep;
	GameObject _sweepOwner;
	internal bool Mine => WeaponIndex == 16;
	PyroGX _ship;
	DescentReactor _reactor;
	GameObject _pilot;
	float _factor = 1, _mineHealth, _checkAt;
	bool PlayerShot => _pilot is not null;
	GameObject Shooter => OwnerRobot.IsValid() ? OwnerRobot.GameObject : _pilot.IsValid() ? _pilot :
		_reactor.IsValid() ? _reactor.GameObject : GameObject;
	GameObject Source => _ship.IsValid() ? _ship.GameObject : Shooter;

	internal static float Radius( PigFile.Weapon w ) => w.Render switch
	{
		2 => GameMount.Current.Pig.Models[w.Model].Radius * 10 / w.Ratio,
		255 => 10,
		_ => w.Blob * 10
	};

	internal readonly record struct Lifetime( DescentLevel Level, Guid Generation )
	{
		internal bool Expired => Level is not null && (!Level.IsValid() || Level.ShotGeneration != Generation);
	}
	Lifetime _life;
	internal bool InCurrentMine => !_life.Expired;
	internal bool BelongsTo( DescentLevel level ) => _life.Level == level && !_life.Expired;
	internal float CollisionRadius => _radius;
	internal int LightSegment = -1;
	[Sync( SyncFlags.FromHost )] public DescentLevel LightOwner { get; private set; }

	internal void DiscardTransient( Lifetime life )
	{
		if ( Mine || _life != life ) return;
		_finished = true;
		GameObject.Destroy();
	}

	internal static DescentShot Launch( DescentRobot owner, int index, Vector3 pos, Vector3 velocity, GameObject target, bool sound = true,
		PyroGX ship = null, GameObject pilot = null, int difficulty = 0, float factor = 1 )
		=> CreateShot( owner, index, pos, velocity, target, sound, ship, pilot, difficulty, factor, null );

	internal static DescentShot ReactorFire( DescentReactor reactor, Vector3 pos, Vector3 direction, int difficulty )
	{
		const int index = 6;
		var w = GameMount.Current.Pig.Weapons[index];
		var shot = CreateShot( null, index, pos, direction * (w.Speed[difficulty] * PolyModelLoader.UnitScale),
			null, true, null, null, difficulty, 1, reactor );
		DescentEffects.PlayClip( w.Flash, pos, w.FlashSize * PolyModelLoader.UnitScale );
		DescentEffects.PlayGameSound( w.FireSound, pos );
		return shot;
	}

	static DescentShot CreateShot( DescentRobot owner, int index, Vector3 pos, Vector3 velocity, GameObject target,
		bool sound, PyroGX ship, GameObject pilot, int difficulty, float factor, DescentReactor reactor )
	{
		var go = new GameObject( true, $"Descent shot {index}" ) { WorldPosition = pos, NetworkMode = NetworkMode.Object };
		go.Tags.Add( "descent_shot" );
		if ( velocity.LengthSquared > 0 ) go.WorldRotation = Rotation.LookAt( velocity );
		var shot = go.AddComponent<DescentShot>();
		shot._reactor = reactor;
		var level = owner.IsValid() ? owner.MineOwner : ship.IsValid() ? ship.SimulationOwner : reactor?.Level;
		if ( level.IsValid() )
		{
			shot._life = new( level, level.ShotGeneration );
			shot.LightOwner = level;
		}
		shot.WeaponIndex = index;
		shot.Difficulty = index == 29 ? difficulty : owner?.Difficulty ?? difficulty;
		shot._ship = ship;
		shot._pilot = pilot;
		shot._factor = factor;
		shot.OwnerRobot = owner;
		shot._target = target;
		shot.Speed = velocity;
		if ( shot.PlayerShot && !shot.IsProxy )
			go.Scene.GetComponent<RobotSceneState>()?.Gunfire( pilot, pos );
		var w = shot.Profile;
		shot._born = Time.Now;
		shot.Expires = Time.Now + w.Lifetime;
		shot._radius = Radius( w );
		shot._mineHealth = w.Strength[shot.Difficulty];
		if ( w.Render == 2 ) go.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://descent/models/model_{w.Model:00}.vmdl" );

		if ( shot.Mine )
		{
			var collider = go.AddComponent<SphereCollider>();
			collider.Radius = shot._radius;
			if ( shot.PlayerShot ) go.Tags.Add( "pyro_mine" );
		}
		if ( Networking.IsActive )
		{
			// Launch size is fixed. Position and orientation are still host-owned.
			go.NetworkSpawn( new NetworkSpawnOptions { Flags = NetworkFlags.NoScaleSync } );
		}
		if ( index is 16 or 19 or 29 )
		{
			DescentEffects.PlayClip( w.Flash, pos, w.FlashSize * 10 );
			if ( sound ) DescentEffects.PlayGameSound( w.FireSound, pos );
		}
		return shot;
	}

	// The host owns flight and detonation. A visual frame must never remove the shot.
	SpriteRenderer _sprite;
	DescentVisuals _visuals;

	void RegisterSprite()
	{
		if ( !_sprite.IsValid() || _visuals.IsValid() ) return;
		_visuals = Scene.GetOrAddComponent<DescentVisuals>();
		_visuals.Animated.Add( this );
	}
	int _frame = -1;
	protected override void OnEnabled()
	{
		if ( Networking.IsHost ) Scene.GetOrAddComponent<RobotSceneState>().Shots.Add( this );
		RegisterSprite();
	}

	protected override void OnDisabled()
	{
		_visuals?.Animated.Remove( this );
		_visuals = null;
		_sweepReady = false;
		_sweep = default;
		_sweepOwner = null;
		if ( Scene.IsValid() ) Scene.GetComponent<RobotSceneState>()?.Shots.Remove( this );
	}

	protected override void OnStart()
	{
		if ( Application.IsHeadless || GameMount.Current?.Pig is null ) return;
		var w = Profile;
		// Runtime PIG sprites have no network resource path. Resolve the
		// bitmap on each peer, just like animated clips (also for late joins).
		if ( w.Render == 1 )
		{
			var sprite = DescentClip.CreateCutout( GameObject );
			sprite.Sprite = GameMount.Current.Frame( w.Bitmap );
			sprite.Size = new Vector2( w.Blob * 20 );
		}
		else if ( w.Render == 3 ) _sprite = DescentClip.CreateSprite( GameObject, w.Clip, w.Blob * 10 );
		RegisterSprite();
		float light = GameMount.Current.Pig.WeaponLight( WeaponIndex );
		if ( !Mine && light > 0 ) DescentClip.CreateLight( GameObject, light, 0 );
	}

	internal void UpdateSpriteFrame( float now )
	{
		if ( !_sprite.IsValid() || GameMount.Current?.Pig is null ) return;
		DescentClip.UpdateSprite( _sprite, Profile.Clip, MathF.Max( Expires - now, 0 ), ref _frame );
	}

	bool Clear( GameObject target, Vector3 start, Vector3 end, bool glass )
	{
		target = DescentRobot.Body( target );
		var ray = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTriggers();
		if ( Source != GameObject ) ray = ray.IgnoreGameObjectHierarchy( Source );
		for ( int i = 0; i < 8; i++ )
		{
			var hit = ray.Run();
			if ( !hit.Hit || hit.GameObject == target || (hit.GameObject.IsValid() && target.IsValid() && target.IsDescendant( hit.GameObject )) ) return true;
			if ( !glass || !hit.GameObject.IsValid() || !IsPane( hit.GameObject ) ) return false;
			ray = ray.IgnoreGameObjectHierarchy( hit.GameObject );
		}
		return false;
	}

	internal static bool IsPane( GameObject obj ) => obj.Tags.Has( "glass" ) ||
		obj.GetComponentInParent<IDamageable>() is Component pane && IsMounted( pane, "Source1.SourceGlassPane" );

	static bool IsMounted( Component actor, string name ) =>
		Game.TypeLibrary.GetType( actor.GetType() )?.FullName == name;

	// Player weapons use the target's disposition toward the pilot, not
	// the ship's faction. Check again at contact as relationships may change.
	bool FriendlyToPilot( BaseNpc npc ) => _pilot.IsValid() && npc.GetDisposition( _pilot ) == Disposition.Friendly;

	bool Eligible( GameObject target )
	{
		if ( !target.IsValid() ) return false;
		var actor = DescentRobot.Actor( target );
		if ( actor == Shooter || actor == Source || Source.IsDescendant( actor ) || DescentCloak.IsCloaked( actor )
			|| actor.GetComponent<DescentRobot>()?.Cloaked == true ) return false;
		if ( actor.GetComponent<PlayerController>().IsValid() )
			return !actor.Tags.Has( "notarget" ) && actor.GetComponent<IDamageable>() is { Health: > 0 };
		if ( PlayerShot && actor.GetComponent<PyroGX>().IsValid() ) return true;
		if ( actor.GetComponent<BaseNpc>() is not { Health: > 0 } npc ) return false;
		if ( PlayerShot )
		{
			// The SWEP's canTrack also applies Descent_SmartCanTarget to
			// ordinary player homers, including while retaining a lock.
			return !actor.Tags.Has( "notarget" ) && !FriendlyToPilot( npc );
		}
		// Only Smart children require a hostile NPC. Ordinary homers exclude friendlies.
		if ( WeaponIndex == 29 || WeaponIndex == 17 ) return OwnerRobot.IsValid() && OwnerRobot.ValidTarget( actor );
		return !OwnerRobot.IsValid() || OwnerRobot.CanReceiveBlast( actor );
	}

	void Track( float dt )
	{
		float threshold = Math.Clamp( 1 - dt, 0.75f, 15f / 16 );
		var forward = WorldRotation.Forward;
		var origin = WorldPosition;
		// Resolve bounds once per lock check. No transform or target survives
		// into another tick except the target selected by Descent_TrackGoal.
		var goal = Eligible( _target ) ? DescentRobot.AimCenter( _target ) : origin;
		var offset = goal - origin;
		if ( offset.LengthSquared < 1 || forward.Dot( offset.Normal ) < threshold
			|| !Clear( _target, origin, goal, true ) )
		{
			_target = null;
			if ( ++_scan % 4 != 0 ) return;
			float best = 0.75f;
			foreach ( var go in Scene.FindInPhysics( new Sphere( origin, 2500 ) ) )
			{
				var actor = DescentRobot.Actor( go );
				if ( !Eligible( actor ) ) continue;
				var center = DescentRobot.AimCenter( actor );
				if ( center.DistanceSquared( origin ) < 1 ) continue;
				float dot = forward.Dot( (center - origin).Normal );
				if ( dot <= best || !Clear( actor, origin, center, true ) ) continue;
				goal = center;
				best = dot;
				_target = actor;
			}
		}
		if ( !_target.IsValid() ) return;
		var wanted = (goal - origin).Normal;
		float speed = Speed.Length, max = Profile.Speed[Difficulty] * 10;
		if ( speed + 10 < max ) speed = MathF.Min( max, speed + max * dt / 2 );
		float turn = Math.Clamp( 1 - Speed.Normal.Dot( wanted ), 0, 0.25f );
		var direction = Speed.Normal + wanted * (Profile.Render == 2 ? 1 : 2);
		if ( direction.LengthSquared > 0 ) Speed = direction.Normal * speed;
		if ( turn > 0.125f ) Expires -= turn * 16 * dt;
	}

	void SmartChildren( Vector3 origin )
	{
		var targets = new List<GameObject>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, 1500 ) ) )
		{
			var candidate = DescentRobot.Actor( obj );
			if ( !targets.Contains( candidate ) && Eligible( candidate ) && Clear( candidate, origin, DescentRobot.AimCenter( candidate ), true ) ) targets.Add( candidate );
			if ( targets.Count == 30 ) break;
		}
		var split = new SmartSplit( Time.Now, origin, Difficulty, OwnerRobot, _ship, _pilot, targets, _life );
		Scene.GetOrAddComponent<RobotSceneState>().Splits.Enqueue( split );
	}

	// Lua captures candidates before radius damage and aims at their current centers
	// on the next tick. The scene owns the pending split independently of the missile.
	internal readonly record struct SmartSplit( float At, Vector3 Position, int Level, DescentRobot Owner,
		PyroGX Ship, GameObject Pilot, List<GameObject> Targets, Lifetime Life )
	{
		internal void Spawn()
		{
			if ( Life.Expired ) return;
			int child = Pilot is not null ? 19 : 29;
			float speed = GameMount.Current.Pig.Weapons[child].Speed[Level] * 10 / 4;
			for ( int i = 0; i < 6; i++ )
			{
				var target = Targets.Count > 0 ? Targets[Game.Random.Int( 0, Targets.Count - 1 )] : null;
				if ( !target.IsValid() ) target = null;
				var dir = target is null ? Vector3.Random.Normal :
					((DescentRobot.AimCenter( target ) - Position).Normal + Vector3.Random.Normal * 0.25f).Normal;
				Launch( Owner.IsValid() ? Owner : null, child, Position, dir * speed, target, i == 0, Ship, Pilot, Level )._life = Life;
			}
		}
	}

	void Damage( IDamageable receiver, float amount, bool blast, Vector3 origin )
	{
		if ( receiver is not Component actor || !actor.IsValid() || amount <= 0 ) return;
		if ( PlayerShot && Mine && blast )
		{
			var target = DescentRobot.Actor( actor.GameObject );
			if ( target.GetComponent<BaseNpc>() is { } npc && (npc.Health <= 0 || FriendlyToPilot( npc )) ) return;
			if ( target.GetComponent<PlayerController>().IsValid() &&
				(target.Tags.Has( "notarget" ) || target.GetComponent<IDamageable>() is not { Health: > 0 }) ) return;
		}
		if ( OwnerRobot.IsValid() && !(Mine && actor == OwnerRobot) )
		{
			var target = DescentRobot.Actor( actor.GameObject );
			// Projectile DealDamage excludes the owner's Lua class even
			// under an explicit hostile relationship. Mines have their own rules.
			if ( blast && !Mine && actor is DescentRobot robot && robot.RobotIndex == OwnerRobot.RobotIndex ) return;
			if ( blast && !OwnerRobot.CanReceiveBlast( target ) ) return;
			if ( !blast && (target.GetComponent<BaseNpc>() is not null || target.GetComponent<PlayerController>() is not null)
				&& !OwnerRobot.ValidTarget( target ) ) return;
		}
		// obj_vj_descent_source_projectile: weapon 13 carries blast/airboat
		// flags on its direct hit without acquiring an area of effect.
		bool heavy = (Mine && blast) || (!PlayerShot && (blast || WeaponIndex == 13));
		if ( heavy && IsMounted( actor, "Source1.Hl2.Gunship" ) ) amount = MathF.Max( amount, 50 );
		var damage = new DamageInfo
		{
			Attacker = Shooter,
			Weapon = GameObject,
			Damage = amount,
			Position = origin,
			Origin = origin,
			Impulse = Speed * Profile.Mass
		};
		damage.Tags.Add( blast ? "explosion" : PlayerShot && WeaponIndex == 11 ? "bullet" : "projectile" );
		if ( !blast && !PlayerShot ) damage.Tags.Add( "energy" );
		if ( heavy )
		{
			damage.Tags.Add( "explosion" );
			damage.Tags.Add( "airboat" );
		}
		receiver.OnDamage( damage );
	}

	void Impact( GameObject hit ) => ImpactAt( hit, WorldPosition );
	void ImpactAt( GameObject hit, Vector3 contact )
	{
		if ( _finished || _life.Expired ) return;
		_finished = true;
		// PhysicsCollide supplies data.HitPos to the projectile blast, split,
		// direct-hit alert and effects. Do not move a persistent shot there.
		var origin = Mine ? WorldPosition : contact;
		DirectTarget = hit;
		if ( hit.IsValid() && Shooter != GameObject ) hit.GetComponentInParent<DescentRobot>()?.RegisterDirectWeaponHit( Shooter, WeaponIndex == 11, origin );
		var w = Profile;
		float radius = w.DamageRadius * 10, amount = w.Strength[Difficulty] * _factor;
		var surface = hit.IsValid() ? hit.GetComponent<DescentWall>() : null;
		bool lava = surface.IsValid() && surface.IsVolatile;
		if ( surface.IsValid() ) surface.Strike( Shooter, contact, amount, w.ImpactSize );
		if ( lava )
		{
			radius += 300;
			amount = w.Strength[Difficulty] / 4 + 10;
		}
		// DispatchTraceAttack on func_breakable_surf is a single bullet
		// strike, even when the projectile also produces a radius blast.
		var pane = !Mine && !PlayerShot && hit.IsValid() ? hit.GetComponentInParent<IDamageable>() as Component : null;
		if ( pane.IsValid() && IsMounted( pane, "Source1.SourceGlassPane" ) )
		{
			var direction = Speed.LengthSquared > 1 ? Speed.Normal : WorldRotation.Forward;
			var strike = new DamageInfo( MathF.Max( amount, 1 ), Shooter, GameObject )
			{
				Position = origin,
				Origin = origin - direction * 64
			};
			strike.Tags.Add( "bullet" );
			((IDamageable)pane).OnDamage( strike );
		}
		else pane = null;
		if ( radius > 0 )
		{
			if ( WeaponIndex == 17 ) SmartChildren( origin );
			if ( !lava )
			{
				DescentEffects.PlayClip( w.RobotHit, origin, w.ImpactSize * 10 );
				DescentEffects.PlayGameSound( Mine ? w.RobotSound : 11, origin );
			}
			var receivers = Scene.FindInPhysics( new Sphere( origin, radius ) )
				.Select( obj => obj.GetComponentInParent<IDamageable>() ).OfType<Component>().Distinct().ToArray();
			foreach ( var receiver in receivers )
			{
				if ( !receiver.IsValid() || receiver == this || receiver == pane || (!Mine && receiver == OwnerRobot) ) continue;
				// A blast reaches the seated ship once, not both the hull and its pilot.
				if ( receiver is not PyroGX && receiver.GameObject.GetComponentInParent<PyroGX>().IsValid() ) continue;
				var center = DescentRobot.AimCenter( receiver.GameObject );
				float damage = amount * (1 - center.Distance( origin ) / radius);
				if ( damage > 0 && Clear( receiver.GameObject, origin, center, false ) )
					Damage( (IDamageable)receiver, damage, true, origin );
			}
		}
		else if ( pane is null && hit.IsValid() ) Damage( (IDamageable)hit.GetComponentInParent<PyroGX>() ?? hit.GetComponentInParent<IDamageable>(), amount, false, origin );
		if ( hit.IsValid() && hit.GetComponentInParent<PlayerController>() is not null )
		{
			DescentEffects.PlayClip( 1, origin, 50 );
			DescentEffects.PlayGameSound( 71, origin );
		}
		else if ( hit.IsValid() && hit.GetComponentInParent<BaseNpc>() is { } npc )
		{
			if ( npc is not DescentRobot ) DescentEffects.PlayClip( 2, origin, npc.GameObject.GetBounds().Size.Length * 3 / 16 );
		}
		else if ( radius == 0 && !(hit.IsValid() && hit.GetComponent<DescentReactor>().IsValid()) )
		{
			DescentEffects.PlayClip( w.WallHit, origin, w.ImpactSize * 10 );
			DescentEffects.PlayGameSound( w.WallSound, origin );
		}
		if ( w.Persistent && hit.IsValid() && (hit.GetComponentInParent<BaseNpc>() is not null || hit.GetComponentInParent<PlayerController>() is not null) )
		{
			_passed = hit;
			_finished = false;
		}
		else GameObject.Destroy();
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Mine || IsProxy || _finished ) return;
		if ( PlayerShot )
		{
			_mineHealth -= hit.Damage;
			if ( _mineHealth <= 0 ) Impact( null );
			return;
		}
		if ( hit.Weapon?.GetComponent<DescentShot>() is not null ) return;
		// obj_vj_descent_proximity_mine: direct weapon contact only. Splash from
		// another Descent weapon never initiates a chain reaction.
		if ( hit.Tags.Has( "explosion" ) )
		{
			if ( hit.Weapon.IsValid() && hit.Origin.Distance( WorldPosition ) <= _radius + 8 ) _queued = true;
			return;
		}
		if ( hit.Tags.Has( "bullet" ) || hit.Tags.Has( "buckshot" ) || hit.Tags.Has( "energy" )
			|| hit.Tags.Has( "plasma" ) || hit.Tags.Has( "shock" ) || hit.Tags.Has( "dissolve" ) ) _queued = true;
	}

	// Lua timer.Simple(0) defers the blast until the collision callbacks finish.
	void WeaponContact( DescentShot other )
	{
		if ( !Mine || PlayerShot || _finished || _queued || (other.Mine && other.Source == Source) ) return;
		float distance = DescentRobot.QuickMagnitude( other.WorldPosition - WorldPosition );
		if ( distance < 50 ) _queued = true;
		else Expires = Time.Now + MathF.Min( distance / 640, 1 );
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _finished ) return;
		if ( _life.Expired || GameMount.Current is null || (Mine && !PlayerShot && !OwnerRobot.IsValid()) ) { GameObject.Destroy(); return; }
		var w = Profile;
		if ( _queued ) { Impact( null ); return; }
		if ( Time.Now >= Expires )
		{
			if ( Mine && !PlayerShot ) _queued = true;
			else if ( w.DamageRadius > 0 ) Impact( null );
			else GameObject.Destroy();
			return;
		}
		if ( Mine && PlayerShot )
		{
			if ( Time.Now < _checkAt ) return;
			_checkAt = Time.Now + 0.1f;
			foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, _radius + 100 ) ) )
			{
				if ( obj == GameObject || !obj.IsValid() ) continue;
				if ( (obj == Source || obj == _pilot || Source.IsDescendant( obj )) && Time.Now - _born < 2 ) continue;
				// The SWEP tests health for proximity, but applies the friendly
				// damage veto only during detonation. A live ally can trip a mine.
				if ( obj.GetComponent<PyroGX>() is { } ship )
				{
					if ( ship.PilotDying || ship.Shields < 0 ) continue;
				}
				else if ( obj.GetComponent<BaseNpc>() is { } npc )
				{
					if ( npc.Health <= 0 ) continue;
				}
				else if ( !obj.GetComponent<PlayerController>().IsValid() ||
					obj.GetComponent<IDamageable>() is not { Health: > 0 } ) continue;
				var bounds = obj.GetBounds();
				if ( WorldPosition.Distance( bounds.Center ) <= _radius + bounds.Size.Length / 2 && Clear( obj, WorldPosition, bounds.Center, false ) )
				{ Impact( obj ); return; }
			}
			return;
		}
		float dt = Math.Clamp( Time.Delta, 0, 0.2f );
		Speed *= Mine ? DescentRobot.Damping( w.Drag, dt ) : MathF.Pow( 1 - Math.Clamp( w.Drag, 0, 0.95f ), dt * 64 );
		if ( w.Homing && Time.Now - _born > 0.125f && Speed.LengthSquared > 1 ) Track( dt );
		if ( Speed.LengthSquared > 1 && (!w.Homing || w.Render == 2) )
		{
			var facing = w.Homing ? WorldRotation.Forward + Speed.Normal * (dt * 8) : Speed;
			if ( facing.LengthSquared > 0 )
			{
				var next = Rotation.LookAt( facing );
				if ( !next.Equals( WorldRotation ) ) WorldRotation = next;
			}
		}
		var start = WorldPosition;
		var end = start + Speed * dt;
		var source = Source;
		var ignore = source != GameObject && (!Mine || Time.Now - _born <= 2) ? source : null;
		// Adding a second hierarchy allocates an immutable ignore list.
		// Reuse only the invariant sphere and owner filter. Never retain a hit,
		// a passed pane or an exception from a previous simulation step.
		if ( !_sweepReady || !ReferenceEquals( _sweepOwner, ignore ) )
		{
			_sweep = Scene.Trace.Sphere( _radius, start, end ).UseHitPosition( true )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTriggers();
			if ( ignore is not null ) _sweep = _sweep.IgnoreGameObjectHierarchy( ignore );
			_sweepOwner = ignore;
			_sweepReady = true;
		}
		var trace = _sweep.FromTo( start, end );
		if ( _passed.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( _passed );
		for ( int i = 0; i < 8; i++ )
		{
			var hit = trace.Run();
			if ( !hit.Hit && !hit.StartedSolid ) { WorldPosition = end; return; }
			var obj = hit.GameObject;
			// PHYSICS.C requests FQ_TRANSPOINT for weapons. Keep the engine
			// sweep for actors behind an open texel, including another weapon.
			if ( obj.IsValid() && obj.Tags.Has( "descent_surface" ) && _life.Level.IsValid()
				&& obj.GetComponentInParent<DescentLevel>() == _life.Level )
			{
				var mineHit = _life.Level.TraceMine( start, end, _radius, DescentLevel.TraceMode.Projectile );
				if ( !mineHit.Blocked && mineHit.Segment >= 0 )
				{
					trace = trace.IgnoreGameObjectHierarchy( obj );
					continue;
				}
			}
			var actor = obj?.GetComponentInParent<BaseNpc>();
			var other = obj?.GetComponent<DescentShot>();
			var target = actor?.GameObject ?? obj?.GetComponentInParent<PlayerController>()?.GameObject
				?? obj?.GetComponentInParent<PyroGX>()?.GetOccupant()?.GameObject;
			if ( (other.IsValid() && other.Source == Source && other.Mine == Mine)
				|| (Mine && target.IsValid() && target != Source && !OwnerRobot.CanReceiveBlast( target ))
				|| (WeaponIndex is 19 or 29 && target.IsValid() && !Eligible( target )) )
			{ trace = trace.IgnoreGameObjectHierarchy( obj ); continue; }
			WorldPosition = hit.EndPosition;
			if ( other.IsValid() && other.Mine && !other.PlayerShot )
			{
				other.WeaponContact( this );
				if ( Mine ) { WeaponContact( other ); return; }
			}
			if ( Mine && target.IsValid() ) { _queued = true; return; }
			if ( actor is null && obj?.GetComponentInParent<PlayerController>() is null &&
				obj?.GetComponentInParent<PyroGX>() is null && (Mine || (WeaponIndex is 19 or 29 && (PlayerShot ? Time.Now - _born < 0.5f : Time.Now - _born <= 0.125f))) )
			{
				Speed -= hit.Normal * (2 * Speed.Dot( hit.Normal ));
				return;
			}
			ImpactAt( obj, hit.StartedSolid ? hit.EndPosition : hit.HitPosition );
			return;
		}
	}
}
