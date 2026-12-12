using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A Killing Floor projectile: grenades, rockets, arrows, saw blades, flare and fireball shots, flame tendrils, medic
/// darts and the pipe bomb. Values come from the projectile's UnrealScript defaults, converted to inches. It does one of:
/// <list type="bullet">
/// <item>flies (optionally falling) and explodes with <see cref="Damage"/> over <see cref="DamageRadius"/>, after a
/// direct hit for <see cref="ImpactDamage"/>;</item>
/// <item>passes through bodies when <see cref="Penetrates"/> (M99, crossbow, buzzsaw), losing damage with each one;</item>
/// <item>heals what it hits when <see cref="Heal"/> is set;</item>
/// <item>settles and waits for Zeds when <see cref="ProximityRadius"/> is set (the pipe bomb).</item>
/// </list>
/// </summary>
[Title( "Killing Floor Projectile" )]
[Category( "Killing Floor" )]
[Icon( "rocket_launch" )]
public sealed class KfProjectile : Component, Component.IDamageable
{
	[Property] public float Speed { get; set; } = 1000;
	[Property] public bool Falling { get; set; }
	/// <summary>Hits closer than this to where the shot was fired are duds: impact damage, no explosion (KF's arming distance).</summary>
	[Property] public float ArmDistance { get; set; }
	/// <summary>Grenades with a fuse bounce until it runs out, then explode.</summary>
	[Property] public float Fuse { get; set; }
	[Property] public float LifeSpan { get; set; } = 10;
	[Property] public float Damage { get; set; }
	[Property] public float ImpactDamage { get; set; }
	[Property] public float DamageRadius { get; set; }
	[Property] public float Heal { get; set; }
	/// <summary>Fire damage: Zeds it hurts start burning (KF's <c>bDealBurningDamage</c> damage types).</summary>
	[Property] public bool Burns { get; set; }
	/// <summary>How hard the blast pushes physics objects (scale of the engine's radius-damage force).</summary>
	[Property, Range( 0, 1 )] public float PushScale { get; set; } = 1;
	/// <summary>An object its blast leaves alone: a burst Bloat's corpse, which threw the globs.</summary>
	[Property] public GameObject Spared { get; set; }
	/// <summary>An extra damage tag for what it hits, for example <c>vomit</c> on Bloat bile (which Bloats ignore).</summary>
	[Property] public string DamageTag { get; set; }
	[Property] public SoundEvent ExplosionSound { get; set; }
	/// <summary>KF effect spawned where it hits (the projectile's <c>ExplosionEmitter</c>). Its trail is a child named "Trail".</summary>
	[Property] public GameObject ImpactEffect { get; set; }

	[Property, Group( "Penetration" )] public bool Penetrates { get; set; }
	/// <summary>Times it ricochets off walls before sticking (the buzzsaw blade's MaxBounces).</summary>
	[Property, Group( "Penetration" )] public int Bounces { get; set; }

	/// <summary>Pipe bomb: Zeds within this many inches set it off once it has armed. 0 for ordinary projectiles.</summary>
	[Property, Group( "Proximity Mine" )] public float ProximityRadius { get; set; }
	[Property, Group( "Proximity Mine" )] public float ArmDelay { get; set; } = 1;
	/// <summary>Warning beeps, 0.15 s apart, before it goes off.</summary>
	[Property, Group( "Proximity Mine" )] public int Countdown { get; set; } = 5;
	[Property, Group( "Proximity Mine" )] public SoundEvent BeepSound { get; set; }

	[Sync] public Vector3 Velocity { get; set; }
	public GameObject Attacker { get; set; }
	public GameObject Weapon { get; set; }

	// IDamageable: only the pipe bomb can be shot (it goes off), so give it nominal health.
	float IDamageable.Health { get => ProximityRadius > 0 ? 1 : 0; set { } }
	float IDamageable.MaxHealth => 1;

	TimeSince _alive;
	Vector3 _origin;
	readonly HashSet<GameObject> _pierced = new();
	bool _stuck;
	TimeSince _settled;
	TimeUntil _nextScan;
	int _beepsLeft = -1;
	TimeUntil _nextBeep;

	bool IsMine => ProximityRadius > 0;

	protected override void OnStart()
	{
		_alive = 0;
		_origin = WorldPosition;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( IsMine ) { MineThink(); if ( _stuck ) return; }
		else
		{
			if ( Fuse > 0 && _alive > Fuse ) { Detonate( null, WorldPosition, Vector3.Up ); return; }
			if ( _alive > (LifeSpan > 0 ? LifeSpan : 10) ) { if ( Penetrates ) Remove(); else Detonate( null, WorldPosition, Vector3.Up ); return; }
			if ( _stuck ) return;
		}

		if ( Falling ) Velocity += Scene.PhysicsWorld.Gravity * Time.Delta;
		var start = WorldPosition;
		var end = start + Velocity * Time.Delta;
		// Corpses don't stop projectiles in KF (UE2 ragdolls don't block them): without this, a buzzsaw blade that kills
		// one Zed ricochets off its ragdoll instead of reaching the next.
		var trace = Scene.Trace.Ray( start, end ).Radius( 1 ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "playerclip", "ragdoll" ).UseHitboxes();
		if ( Attacker.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Attacker );
		if ( Weapon.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Weapon );
		foreach ( var body in _pierced ) if ( body.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( body );
		var tr = trace.Run();
		if ( !tr.Hit )
		{
			WorldPosition = end;
			if ( Velocity.LengthSquared > 1 && !IsMine ) WorldRotation = Rotation.LookAt( Velocity );
			return;
		}

		var damageable = tr.GameObject?.GetComponentInParent<Component.IDamageable>();
		if ( IsMine ) { Settle( tr, damageable ); return; }
		if ( Penetrates ) { Pierce( tr, damageable ); return; }
		// A fused grenade bounces off the world rather than exploding on contact.
		if ( Fuse > 0 && damageable is null )
		{
			Velocity = Vector3.Reflect( Velocity, tr.Normal ) * 0.45f;
			WorldPosition = tr.EndPosition + tr.Normal;
			return;
		}
		Detonate( tr.GameObject, tr.EndPosition, tr.Normal, tr.Hitbox );
	}

	/// <summary>
	/// KF's bolts and the M99 bullet: hit a body, keep flying with less damage and speed (damage / 1.25, speed x 0.85),
	/// and stick in the first wall. The buzzsaw blade ricochets off walls first.
	/// </summary>
	void Pierce( SceneTraceResult tr, Component.IDamageable target )
	{
		if ( target is Component body )
		{
			Hurt( target, Damage, tr.EndPosition, tr.Normal, tr.Hitbox, "bullet" );
			// The damageable's own object, not Root: NPCs may be parented under other objects.
			_pierced.Add( body.GameObject );
			Damage /= 1.25f;
			Velocity *= 0.85f;
			WorldPosition = tr.EndPosition;
			return;
		}
		if ( Bounces > 0 )
		{
			Bounces--;
			Velocity = Vector3.Reflect( Velocity, tr.Normal );
			WorldPosition = tr.EndPosition + tr.Normal;
			_pierced.Clear();
			return;
		}
		// Embed in the wall; it disappears after its lifespan.
		WorldPosition = tr.EndPosition;
		Velocity = Vector3.Zero;
		_stuck = true;
	}

	/// <summary>The pipe bomb bounces with KF's damping (0.25 into the surface, 0.4 along it) and settles when slow.</summary>
	void Settle( SceneTraceResult tr, Component.IDamageable hit )
	{
		var normalPart = tr.Normal * Vector3.Dot( Velocity, tr.Normal );
		Velocity = -normalPart * 0.25f + (Velocity - normalPart) * 0.4f;
		WorldPosition = tr.EndPosition + tr.Normal * 0.5f;
		// Touching a pawn only stops it, as in KF; on the ground it settles once it slows down.
		if ( hit is not null || (Velocity.Length < 12 && tr.Normal.z > 0.5f) )
		{
			Velocity = Vector3.Zero;
			_stuck = true;
			_settled = 0;
			WorldRotation = Rotation.LookAt( Vector3.Cross( tr.Normal, Vector3.Right ).Normal, tr.Normal );
		}
	}

	/// <summary>
	/// Once settled and armed (<see cref="ArmDelay"/>, KF's one second), scan four times a second for anyone alive within
	/// <see cref="ProximityRadius"/>: Zeds, other NPCs and players, the thrower included. When someone is near, beep,
	/// then explode. (KF only arms against the other team; a sandbox has no teams.)
	/// </summary>
	void MineThink()
	{
		if ( !_stuck || _settled < ArmDelay ) return;
		if ( _beepsLeft > 0 )
		{
			if ( _nextBeep > 0 ) return;
			_beepsLeft--;
			_nextBeep = 0.15f;
			PlaySoundAt( BeepSound, WorldPosition );
			if ( _beepsLeft == 0 ) Detonate( null, WorldPosition, Vector3.Up );
			return;
		}
		if ( _nextScan > 0 ) return;
		_nextScan = 0.25f;
		if ( Scene.FindInPhysics( new Sphere( WorldPosition, ProximityRadius ) ).Any( IsAliveCreature ) ) _beepsLeft = Math.Max( Countdown, 1 );
	}

	/// <summary>A living NPC or player, found from any of its colliders.</summary>
	static bool IsAliveCreature( GameObject hit )
	{
		if ( hit.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is { } npc ) return npc.Health > 0;
		if ( hit.GetComponentInParent<PlayerController>() is not { } player ) return false;
		return player.GameObject.GetComponentInParent<IDamageable>() is not { } damageable || damageable.Health > 0;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		// Shooting a pipe bomb sets it off (KF's TakeDamage); other projectiles ignore damage.
		if ( !IsMine || IsProxy || !IsValid ) return;
		Detonate( null, WorldPosition, Vector3.Up );
	}

	void Detonate( GameObject hit, Vector3 position, Vector3 normal, Hitbox hitbox = null )
	{
		if ( !IsValid ) return;
		var target = hit?.GetComponentInParent<Component.IDamageable>();
		bool dud = ArmDistance > 0 && hit is not null && position.Distance( _origin ) < ArmDistance;
		if ( dud )
		{
			if ( ImpactDamage > 0 && target is not null ) Hurt( target, ImpactDamage, position, normal, hitbox, "bullet" );
			Remove();
			return;
		}
		if ( Heal > 0 )
		{
			if ( target is not null && target.Health > 0 ) target.Health = MathF.Min( target.Health + Heal, target.MaxHealth > 0 ? target.MaxHealth : 100 );
		}
		else
		{
			float direct = ImpactDamage > 0 ? ImpactDamage : DamageRadius <= 0 ? Damage : 0;
			if ( direct > 0 && target is not null ) Hurt( target, direct, position, normal, hitbox, "bullet" );
			if ( DamageRadius > 0 && Damage > 0 )
			{
				if ( IsExplosive ) Explode( position, normal );
				else Splash( position + normal );
			}
		}
		if ( ExplosionSound is not null ) PlaySoundAt( ExplosionSound, position, ExplosionLoudness );
		if ( ImpactEffect is not null ) SpawnEffectAt( ImpactEffect, position, normal );
		Remove();
	}

	/// <summary>
	/// A real explosion (KF <c>MomentumTransfer</c> of 50000 or more: grenades, rockets, the pipe bomb). It goes through
	/// the engine's radius damage, tagged <c>explosion</c>, so games throw players and props about as they do for their
	/// own explosives.
	/// </summary>
	bool IsExplosive => PushScale >= 1;

	void Explode( Vector3 position, Vector3 normal )
	{
		var blast = new DamageInfo { Damage = Damage, Attacker = Attacker, Weapon = Weapon, Position = position, Origin = position };
		blast.Tags.Add( "explosion" );
		if ( Burns ) blast.Tags.Add( "burn" );
		if ( !string.IsNullOrEmpty( DamageTag ) ) blast.Tags.Add( DamageTag );
		RadiusDamage.ApplyDamage( new Sphere( position + normal, DamageRadius ), blast, PushScale, ignore: Spared.IsValid() ? Spared : GameObject );
	}

	/// <summary>
	/// A splash that hurts without throwing anything (flame tendrils, Bloat bile: KF momentum 0 to 2000). Damage falls
	/// off with distance as in KF's <c>HurtRadius</c>. The shooter is left alone, as <c>FlameTendril.ProcessTouch</c>
	/// skips its Instigator, and so is <see cref="Spared"/>. It isn't tagged <c>explosion</c>, so games don't apply
	/// explosion knockback.
	/// </summary>
	void Splash( Vector3 center )
	{
		var hurt = new HashSet<Component.IDamageable>();
		foreach ( var other in Scene.FindInPhysics( new Sphere( center, DamageRadius ) ) )
		{
			if ( other.GetComponentInParent<Component.IDamageable>() is not { } target || target is not Component found ) continue;
			if ( found.GameObject == GameObject || !hurt.Add( target ) ) continue;
			if ( IsPartOf( found.GameObject, Attacker ) || IsPartOf( found.GameObject, Spared ) ) continue;
			float falloff = 1 - MathF.Max( 0, (found.WorldPosition.Distance( center ) - Units.Inches( 25 )) / DamageRadius );
			if ( falloff <= 0 ) continue;
			Hurt( target, Damage * falloff, found.WorldPosition, (found.WorldPosition - center).Normal, null, Burns ? "burn" : "splash" );
		}

		static bool IsPartOf( GameObject candidate, GameObject owner ) =>
			owner.IsValid() && (candidate == owner || candidate.IsDescendant( owner ) || owner.IsDescendant( candidate ));
	}

	/// <summary>
	/// Removes the projectile. As KF's <c>FlameTrail.Kill()</c>, its trail stops emitting and stays until its last
	/// particles die (it is released before destruction, as destroyed objects take their children with them).
	/// </summary>
	void Remove()
	{
		if ( GameObject.Children.FirstOrDefault( c => c.Name == "Trail" ) is { } trail && trail.IsValid() )
		{
			trail.SetParent( null, true );
			Component.ITemporaryEffect.DisableLoopingEffects( trail );
			trail.AddComponent<TemporaryEffect>();
		}
		GameObject.Destroy();
	}

	[Rpc.Broadcast]
	void SpawnEffectAt( GameObject prefab, Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || prefab is null ) return;
		// KF spawns impacts 20 units off the surface, facing out of it.
		prefab.Clone( new Transform( position + normal * Units.Inches( 20 ), Rotation.LookAt( normal ) ) );
	}

	void Hurt( Component.IDamageable target, float amount, Vector3 position, Vector3 normal, Hitbox hitbox, string tag )
	{
		var info = new DamageInfo( amount, Attacker, Weapon, hitbox ) { Position = position, Origin = position - Velocity.Normal * 16, Normal = normal };
		info.Tags.Add( tag );
		if ( Burns ) info.Tags.Add( "burn" );
		if ( !string.IsNullOrEmpty( DamageTag ) ) info.Tags.Add( DamageTag );
		target.OnDamage( info );
	}

	/// <summary>
	/// Explosions carry twice as far as other KF sounds (4096 inches against 2048) and play half as loud again. Tune
	/// here: these are by ear.
	/// </summary>
	const float ExplosionLoudness = 1.5f, ExplosionDistance = 4096;

	[Rpc.Broadcast]
	void PlaySoundAt( SoundEvent sound, Vector3 position, float loudness = 1 )
	{
		if ( Application.IsDedicatedServer || sound is null ) return;
		var handle = Sound.Play( sound, position );
		if ( loudness > 1 && handle.IsValid() )
		{
			handle.Volume *= loudness;
			handle.Distance = MathF.Max( handle.Distance, ExplosionDistance );
		}
	}
}
