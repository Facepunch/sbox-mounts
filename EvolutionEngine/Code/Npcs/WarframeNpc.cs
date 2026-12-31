using System;
using Sandbox.Npcs;

namespace EvolutionEngine;

/// <summary>
/// An enemy with a skeleton of its own. The citizen's animation graph does not fit that, so this plays the model's animations
/// directly. The host decides what the enemy does, and every machine works out the animation from that.
/// </summary>
[Title( "Warframe Enemy" )]
[Category( "Warframe" )]
public sealed partial class WarframeNpc : BaseNpc
{
	/// <summary>The least time between bursts, because some weapons leave that to the game's code.</summary>
	const float ShortestPause = 0.6f;
	const float RepathTime = 0.4f;
	/// <summary>How long to look for a target that is out of sight.</summary>
	const float SearchTime = 12;
	const float WanderDistance = 500;
	/// <summary>How far to stay from a target at most, so that weapons with a long range do not leave the enemy standing far away.</summary>
	const float FurthestStand = 700;
	/// <summary>Attack only when facing the target this closely, as a cosine.</summary>
	const float Facing = 0.9f;

	[Property] public NpcSide Side { get; set; }
	[Property] public bool IsMelee { get; set; }
	[Property, Group( "Attack" )] public float Damage { get; set; }
	[Property, Group( "Attack" )] public int Pellets { get; set; } = 1;
	/// <summary>In shots per minute.</summary>
	[Property, Group( "Attack" )] public float FireRate { get; set; } = 60;
	/// <summary>How far shots can miss, in degrees.</summary>
	[Property, Group( "Attack" )] public float Spread { get; set; }
	/// <summary>The shortest and longest time to keep firing. Zero fires once.</summary>
	[Property, Group( "Attack" )] public Vector2 BurstTime { get; set; }
	[Property, Group( "Attack" )] public Vector2 PauseTime { get; set; }
	[Property, Group( "Attack" )] public Vector2 PreferredRange { get; set; }
	/// <summary>How far a melee attack reaches.</summary>
	[Property, Group( "Attack" )] public float Reach { get; set; } = 80;
	/// <summary>When a melee attack hits, as a fraction of its animation.</summary>
	[Property, Group( "Attack" )] public float HitTime { get; set; } = 0.4f;
	/// <summary>When a gun fires, as a fraction of its animation.</summary>
	[Property, Group( "Attack" )] public float ShotTime { get; set; }
	/// <summary>Whether no body stays behind.</summary>
	[Property] public bool Bursts { get; set; }
	[Property, Group( "Animation" )] public float WalkClipSpeed { get; set; }
	[Property, Group( "Animation" )] public float RunClipSpeed { get; set; }
	[Property, Group( "Animation" )] public List<float> AttackDurations { get; set; } = [];
	/// <summary>How fast each attack animation moves forward, for lunges.</summary>
	[Property, Group( "Animation" )] public List<float> AttackSpeeds { get; set; } = [];
	[Property, Group( "Animation" )] public List<float> DeathDurations { get; set; } = [];

	/// <summary>The attack that is going on, or -1.</summary>
	[Sync( SyncFlags.FromHost )] int Attack { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] int AttackSerial { get; set; }
	[Sync( SyncFlags.FromHost )] bool IsAlert { get; set; }
	int _shownAttack;

	GameObject _target;
	Vector3 _lastSeen, _home;
	TimeSince _sinceSeen = 1000, _sincePath = 1000, _sinceAttack = 1000;
	TimeUntil _nextAttack, _nextShot, _burstEnd, _nextWander;
	TimeSince _sinceThought;
	bool _hasHit;
	/// <summary>The next melee attack. It stays the same until it is used, because each starts from another distance.</summary>
	int _swing;

	public override string Faction => Side == NpcSide.Infested ? Factions.Monster : Factions.Enemy;

	protected override void SetupRelationships()
	{
		SetRelationship( Factions.Player, Disposition.Hostile );
		SetRelationship( Factions.Ally, Disposition.Hostile );
		SetRelationship( Factions.Citizen, Disposition.Hostile );
		SetRelationship( Side == NpcSide.Infested ? Factions.Enemy : Factions.Monster, Disposition.Hostile );
	}

	/// <summary>The Grineer and the Corpus are both enemies of players, but also of each other.</summary>
	protected override Relationship GetFallbackRelationship( GameObject other )
	{
		// Only asked when neither the game nor SetupRelationships said anything about the other.
		var npc = other.IsValid() ? other.GetComponent<WarframeNpc>() ?? other.Root.GetComponent<WarframeNpc>() : null;
		if ( !npc.IsValid() ) return base.GetFallbackRelationship( other );
		return new( npc.Side == Side ? Disposition.Friendly : Disposition.Hostile );
	}

	protected override void OnStart()
	{
		base.OnStart();
		_home = WorldPosition;
		_nextWander = Game.Random.Float( 2, 8 );
		// Joining late does not replay the last attack.
		_shownAttack = AttackSerial;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsValid ) return;
		// Being carried, thrown or switched off stops the thinking in the middle of an attack, which would then go on forever.
		if ( Networking.IsHost && _sinceThought > 0.5f )
		{
			if ( Attack >= 0 ) EndAttack( ShortestPause );
			IsAlert = false;
		}
		Animate();
		ShowPresence();
	}

	/// <summary>The senses look for players, and can't see one who is inside a vehicle.</summary>
	GameObject FindVehicle()
	{
		WarframeVehicle best = null;
		float bestDistance = Senses?.SightRange ?? 0;
		foreach ( var vehicle in Scene.GetAll<WarframeVehicle>() )
		{
			if ( vehicle.HasExposedDriver || vehicle.GetOccupant() is not { } driver || GetDisposition( driver.GameObject ) != Disposition.Hostile ) continue;
			var offset = vehicle.WorldPosition - WorldPosition;
			if ( offset.Length > bestDistance || (!IsAlert && WorldRotation.Forward.Dot( offset.Normal ) < -0.15f) ) continue;
			if ( !EntityEffects.CanSee( GameObject, EyePosition, vehicle.GameObject, vehicle.Middle ) ) continue;
			(best, bestDistance) = (vehicle, offset.Length);
		}
		return best?.GameObject;
	}

	protected override Vector3 CalculateAimPoint( GameObject target )
		=> target.GetComponent<WarframeVehicle>() is { } vehicle ? vehicle.Middle : base.CalculateAimPoint( target );

	protected override void Think()
	{
		_sinceThought = 0;
		var target = Senses?.FindBestTarget() ?? FindVehicle();
		if ( target.IsValid() )
		{
			_target = target;
			_lastSeen = target.WorldPosition;
			_sinceSeen = 0;
		}
		bool sees = target.IsValid();
		IsAlert = _sinceSeen < SearchTime;

		if ( Attack >= 0 )
		{
			if ( IsMelee ) ContinueSwing();
			else ContinueBurst( sees );
			return;
		}
		if ( !IsAlert )
		{
			_target = null;
			Animation?.ClearLookTarget();
			Wander();
			return;
		}
		if ( !sees )
		{
			Animation?.ClearLookTarget();
			Approach( _lastSeen, 40, null );
			return;
		}

		float distance = WorldPosition.Distance( target.WorldPosition );
		Animation?.SetLookTarget( target );
		if ( IsMelee )
		{
			// A lunge covers some of the distance before it hits.
			float start = Reach + AttackSpeeds.ElementAtOrDefault( _swing ) * AttackDurations.ElementAtOrDefault( _swing ) * HitTime;
			if ( distance > start ) Approach( target.WorldPosition, Reach * 0.6f, target );
			else if ( _nextAttack && IsFacing( target ) ) StartAttack( _swing );
			else StopMoving();
			return;
		}

		float range = Math.Min( PreferredRange.y, Senses.SightRange );
		float stand = Math.Min( PreferredRange.x + (PreferredRange.y - PreferredRange.x) * 0.3f, FurthestStand );
		if ( _nextAttack && distance <= range )
		{
			StopMoving();
			if ( IsFacing( target ) ) StartAttack( 0 );
		}
		else if ( distance > stand ) Approach( target.WorldPosition, stand, target );
		else StopMoving();
	}

	/// <summary>Goes to a noise, or walks around where it was put.</summary>
	void Wander()
	{
		if ( Senses?.Disturbance is { } noise && noise.Source != GameObject )
		{
			Approach( noise.Position, 80, null );
			_nextWander = Game.Random.Float( 5, 10 );
			return;
		}
		if ( !_nextWander || Movement is null ) return;
		_nextWander = Game.Random.Float( 6, 15 );
		var goal = _home + (Vector3.Random.WithZ( 0 ).Normal * Game.Random.Float( 100, WanderDistance ));
		if ( Movement.ProjectPoint( goal ) is { } point ) Movement.MoveTo( point, 20, WalkClipSpeed );
	}

	void Approach( Vector3 goal, float stop, GameObject target )
	{
		if ( _sincePath < RepathTime || Movement is null ) return;
		_sincePath = 0;
		if ( WorldPosition.Distance( goal ) <= stop ) Movement.Stop();
		else Movement.MoveTo( goal, stop, target.IsValid() || IsAlert ? Movement.RunSpeed : Movement.WalkSpeed );
	}

	void StopMoving()
	{
		if ( Movement?.MoveTarget is not null ) Movement.Stop();
		_sincePath = RepathTime;
	}

	bool IsFacing( GameObject target )
	{
		var direction = (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		// Straight above or below has no direction.
		return direction.Length < 0.5f || WorldRotation.Forward.WithZ( 0 ).Normal.Dot( direction ) > Facing;
	}

	void StartAttack( int index )
	{
		if ( AttackDurations.Count == 0 ) return;
		StopMoving();
		Attack = index;
		AttackSerial++;
		_sinceAttack = 0;
		_hasHit = false;
		_nextShot = AttackDurations[index] * ShotTime;
		_burstEnd = Game.Random.Float( BurstTime.x, BurstTime.y );
		if ( !IsMelee ) EmitStimulus( StimulusKinds.Gunshot );
	}

	void EndAttack( float pause )
	{
		Attack = -1;
		_nextAttack = pause;
		_swing = Game.Random.Int( 0, AttackDurations.Count - 1 );
		StopMoving();
	}

	void ContinueSwing()
	{
		float duration = AttackDurations[Attack];
		if ( !_hasHit )
		{
			float speed = AttackSpeeds.ElementAtOrDefault( Attack );
			if ( speed > 1 && _target.IsValid() && _sincePath > 0.1f )
			{
				_sincePath = 0;
				// It still has some speed when it gets there, which should not carry it into the target.
				if ( WorldPosition.Distance( _target.WorldPosition ) < Reach * 0.6f ) StopMoving();
				else Movement?.MoveTo( _target.WorldPosition, Reach * 0.5f, speed );
			}
			if ( _sinceAttack >= duration * HitTime )
			{
				_hasHit = true;
				StopMoving();
				Hit();
			}
		}
		if ( _sinceAttack >= duration ) EndAttack( 0.2f );
	}

	void Hit()
	{
		if ( !IsLiveTarget( _target ) || WorldPosition.Distance( _target.WorldPosition ) > Reach * 1.2f || !IsFacing( _target ) ) return;
		var aim = CalculateAimPoint( _target );
		var trace = Scene.Trace.Ray( EyePosition, aim ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit && trace.GameObject?.Root != _target.Root ) return;
		var damage = new DamageInfo
		{
			Damage = Damage,
			Attacker = GameObject,
			Weapon = GameObject,
			Origin = EyePosition,
			Position = trace.Hit ? trace.HitPosition : aim,
			Impulse = (aim - EyePosition).Normal * Damage * 100
		};
		damage.Tags.Add( "melee" );
		// What makes something a target can be on a child of it.
		_target.GetComponentInChildren<IDamageable>()?.OnDamage( damage );
		ShowStrike( damage.Position, (EyePosition - aim).Normal );
	}

	void ContinueBurst( bool sees )
	{
		if ( sees ) Animation?.SetLookTarget( _target );
		// A slow machine fires the shots that it missed, up to a limit.
		for ( int i = 0; i < 4 && _nextShot && (_burstEnd > 0 || !_hasHit) && _target.IsValid(); i++ )
		{
			Shoot();
			_hasHit = true;
			_nextShot = _nextShot.Relative + 60 / Math.Max( FireRate, 1 );
		}
		bool fires = _burstEnd > 0 && _sinceSeen < 0.5f;
		// A single shot still shows its whole animation, and a charged one still has to come.
		if ( fires || ((BurstTime.y <= 0 || (!_hasHit && ShotTime > 0)) && _sinceAttack < AttackDurations[0]) ) return;
		EndAttack( Math.Max( Game.Random.Float( PauseTime.x, PauseTime.y ), ShortestPause ) );
	}

	void Shoot()
	{
		// Shots start at the eyes, so that what the enemy sees is also what it can hit. They are shown from the muzzle.
		var origin = EyePosition;
		var aim = Rotation.LookAt( CalculateAimPoint( _target ) - origin );
		for ( int i = 0; i < Pellets; i++ )
		{
			var direction = (aim * Rotation.FromRoll( Game.Random.Float( 360 ) ) * Rotation.FromPitch( Game.Random.Float( Spread ) )).Forward;
			var trace = Scene.Trace.Ray( origin, origin + direction * 8000 ).IgnoreGameObjectHierarchy( GameObject )
				.WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip" ).UseHitboxes( true ).Run();
			BaseCombatWeapon.ShootBullet( trace, Damage, Damage * 20, GameObject, GameObject, new TagSet( ["bullet"] ) );
			ShowShot( i == 0, trace.EndPosition, trace.Hit ? trace.Normal : default );
		}
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		var damage = e.DamageInfo;
		var at = damage.Position.IsNearZeroLength ? WorldPosition + Vector3.Up * EyeHeight * 0.7f : damage.Position;
		var from = e.Instigator.IsValid() ? e.Instigator.WorldPosition + Vector3.Up * EyeHeight * 0.7f : EyePosition;
		ShowHurt( at, (at - from).Normal, e.AcceptedDamage, damage.Hitbox?.Tags.Has( "head" ) == true );
		// Look for whoever did it, unless there is something to fight already.
		if ( !e.Instigator.IsValid() || e.Instigator == GameObject || _sinceSeen < 2 || GetRelationship( e.Instigator ).Disposition != Disposition.Hostile ) return;
		_lastSeen = e.Instigator.WorldPosition;
		_sinceSeen = 0;
	}

	/// <summary>The game has animations for dying, so a body that plays one of those stays behind instead of a limp one.</summary>
	protected override GameObject CreateRagdoll()
	{
		if ( DeathDurations.Count == 0 || !Renderer.IsValid() ) return null;
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 16, WorldPosition + Vector3.Down * 2000 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "npc", "player", "playercontroller", "trigger", "debris", "ragdoll" ).Run();
		var corpse = new GameObject( false, $"{GameObject.Name} corpse" ) { NetworkMode = NetworkMode.Object };
		corpse.Tags.Add( "debris", "removable" );
		corpse.WorldTransform = WorldTransform.WithPosition( ground.Hit ? ground.EndPosition : WorldPosition );
		var renderer = corpse.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Renderer.Model;
		renderer.UseAnimGraph = false;
		var dead = corpse.AddComponent<WarframeCorpse>();
		dead.Death = Game.Random.Int( 0, DeathDurations.Count - 1 );
		(dead.EnemyId, dead.AvatarPath, dead.Age) = (EnemyId, AvatarPath, 0);
		if ( Bursts ) dead.Lifetime = 0.1f;
		corpse.Enabled = true;
		corpse.NetworkSpawn( true, null );
		return null;
	}

	void Animate()
	{
		if ( !Renderer.IsValid() || Animation is null ) return;
		if ( Attack >= 0 )
		{
			bool isNew = _shownAttack != AttackSerial;
			_shownAttack = AttackSerial;
			Play( $"attack{Attack}", !IsMelee && BurstTime.y > 0, 1, isNew );
			return;
		}

		float speed = Animation.MoveVelocity.WithZ( 0 ).Length;
		if ( speed < 10 ) Play( IsAlert ? "combat" : "idle", true, 1 );
		// Changes where both animations are equally far off, and a bit lower on the way back so that it doesn't flicker.
		else if ( speed > MathF.Sqrt( WalkClipSpeed * RunClipSpeed ) * (Renderer.Sequence.Name == "run" ? 0.85f : 1) || WalkClipSpeed < 1 ) Play( "run", true, Pace( speed, RunClipSpeed ) );
		else Play( "walk", true, Pace( speed, WalkClipSpeed ) );

		// Feet match the ground.
		static float Pace( float speed, float clipSpeed ) => clipSpeed > 1 ? Math.Clamp( speed / clipSpeed, 0.4f, 2 ) : 1;
	}

	void Play( string name, bool loops, float rate, bool restart = false )
	{
		var sequence = Renderer.Sequence;
		sequence.PlaybackRate = rate;
		if ( sequence.Name == name && !restart ) return;
		sequence.Blending = true;
		sequence.Looping = loops;
		sequence.Name = name;
		if ( restart ) sequence.Time = 0;
	}
}
