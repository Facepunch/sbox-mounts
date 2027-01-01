using System;

namespace Source1.Doi;

/// <summary>A thrown grenade of Day of Infamy. Its blast, cloud and sounds come from the explosive entry its weapon names.</summary>
public abstract class Grenade : Dods.ThrownGrenade
{
	[Sync( SyncFlags.FromHost )] public string Particle { get; set; }
	[Sync( SyncFlags.FromHost )] public string BlastSound { get; set; }
	[Sync( SyncFlags.FromHost )] public string Bounce { get; set; }

	/// <summary>What this grenade is, known on the host.</summary>
	protected Explosive Payload { get; private set; }

	protected override string BounceSound => Bounce;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost || !Weapon.IsValid() || WeaponSetup.Of( Weapon )?.Data is not WeaponData { Payload: { } thrown } ) return;
		(Particle, BlastSound, Bounce) = (thrown.Particle, thrown.Sound, thrown.Bounce);
		Payload = thrown;
		Configure( thrown );
	}

	/// <summary>Runs on the host once the grenade knows what it is.</summary>
	protected abstract void Configure( Explosive thrown );
}

/// <summary>A grenade that goes off after its fuse, or where it lands when it has none.</summary>
public abstract class DetonatingGrenade : Grenade
{
	float _fuse = 5;
	bool _impact;
	bool _detonated;
	protected override float Lifetime => _fuse;
	protected internal override BlastMode Blast => BlastMode.Traced;

	protected override void Configure( Explosive thrown )
	{
		_impact = thrown.Impact && thrown.Fuse <= 0;
		// A grenade that goes off on impact still burns out in the end if it never lands.
		_fuse = thrown.Fuse > 0 ? thrown.Fuse : _impact ? 15 : 3;
	}

	public override void OnCollisionStart( Collision collision )
	{
		base.OnCollisionStart( collision );
		if ( _impact && Networking.IsHost && Age > 0.05f ) Expire();
	}

	protected override void Expire()
	{
		// Two contacts in one frame must not make two blasts.
		if ( _detonated ) return;
		_detonated = true;
		SceneTraceResult TraceFloor( Vector3 start ) => Scene.Trace.Ray( start, start + Vector3.Down * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		var floor = TraceFloor( WorldPosition + Vector3.Up * 8 );
		if ( floor.StartedSolid ) floor = TraceFloor( WorldPosition );
		if ( floor.Hit ) WorldPosition = floor.EndPosition + floor.Normal * 0.6f;
		Detonate( floor.Hit ? Rotation.LookAt( floor.Normal ) : Rotation.Identity, Payload );
	}

	protected abstract void Detonate( Rotation rotation, Explosive payload );
}

/// <summary>Damages by distance from the blast.</summary>
[WeaponProjectile( Projectile.Kinds.DoiFrag )]
public sealed class FragGrenade : DetonatingGrenade
{
	protected override void Detonate( Rotation rotation, Explosive payload ) => Explode( particle: Particle, rotation: rotation, sound: BlastSound );
}

/// <summary>Goes off where it lands and leaves the ground burning for a while.</summary>
[WeaponProjectile( Projectile.Kinds.DoiFire )]
public sealed class FireGrenade : DetonatingGrenade
{
	protected override void Detonate( Rotation rotation, Explosive payload )
	{
		if ( payload is { AreaTime: > 0 } fire )
		{
			var area = new GameObject( true, "burning ground" ) { WorldPosition = WorldPosition };
			area.Tags.Add( "removable" );
			var burn = area.AddComponent<BurnArea>();
			(burn.Radius, burn.Interval, burn.Duration, burn.Amount, burn.Attacker, burn.Source) = (fire.AreaRadius, fire.AreaInterval, fire.AreaTime, fire.AreaDamage, Attacker, Weapon?.GameObject);
		}
		Explode( particle: Particle, rotation: rotation, sound: BlastSound );
	}
}

/// <summary>Burns whatever stands within its radius at an interval, until its time is up. It exists only on the host.</summary>
[Hide]
public sealed class BurnArea : Component
{
	public float Radius, Interval = 0.25f, Duration, Amount;
	public GameObject Attacker, Source;
	TimeSince _age;
	TimeUntil _next;

	protected override void OnStart() => _age = 0;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _age > Duration )
		{
			GameObject.Destroy();
			return;
		}
		if ( _next > 0 ) return;
		_next = MathF.Max( Interval, 0.05f );
		var origin = WorldPosition + Vector3.Up;
		var victims = new HashSet<GameObject>();
		foreach ( var hit in Scene.FindInPhysics( new Sphere( origin, Radius ) ) )
			if ( hit.GetComponentInParent<Component.IDamageable>() is Component victim && victim.IsValid() ) victims.Add( victim.GameObject );
		foreach ( var target in victims )
		{
			if ( !target.IsValid() ) continue;
			var info = new DamageInfo { Damage = Amount, Origin = origin, Position = target.WorldPosition, Weapon = Source.IsValid() ? Source : GameObject, Attacker = Attacker.IsValid() ? Attacker : GameObject };
			info.Tags.Add( "burn" );
			foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( info );
		}
	}
}

/// <summary>Bursts into a cloud once it comes to rest after its fuse.</summary>
[WeaponProjectile( Projectile.Kinds.DoiSmoke )]
public sealed class SmokeGrenade : Grenade, ISmokeCloud
{
	[Sync( SyncFlags.FromHost )] public float SmokeStart { get; private set; }
	float _fuse = 0.5f;
	bool _emitting;
	protected override float Lifetime => _fuse;

	protected override void Configure( Explosive thrown ) => _fuse = thrown.Fuse > 0 ? thrown.Fuse : 0.5f;

	protected override void Expire()
	{
		if ( SmokeStart > 0 )
		{
			if ( Time.Now - SmokeStart > 24 ) GameObject.Destroy();
			return;
		}
		var body = GetComponent<Rigidbody>();
		if ( body.Velocity.LengthSquared >= 15 * 15 ) return;
		body.MotionEnabled = false;
		SmokeStart = Time.Now;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || SmokeStart <= 0 ) return;
		if ( !_emitting && Renderer.IsValid() && Renderer.Model.IsValid() && !Renderer.Model.IsError )
		{
			_emitting = true;
			if ( Particle is not null ) MountedEffects.Attach( Particle, GameObject, MountName, new Transform( Vector3.Zero, WorldRotation.Inverse ) );
			if ( Sounds.Sound( BlastSound, MountName ) is { } sound ) GameObject.PlaySound( sound );
			SmokeFog.Ensure( Scene );
		}
		if ( Renderer.IsValid() ) Renderer.Tint = Color.White.WithAlpha( (1 - (Time.Now - SmokeStart - 10) / 4).Clamp( 0, 1 ) );
	}

	public float FogAlpha( Vector3 eye )
	{
		if ( SmokeStart <= 0 ) return 0;
		var t = Time.Now - SmokeStart;
		var radius = 330 * MathF.Sin( (t / 2).Clamp( 0, 1 ) * MathF.PI / 2 );
		if ( radius <= 0 ) return 0;
		var fade = MathF.Min( t / 3, (12 - t) / 3 ).Clamp( 0, 1 );
		var distance = eye.Distance( WorldPosition + Vector3.Up * 32 );
		return fade * fade * (3 - 2 * fade) * ((radius - distance) / (0.7f * radius)).Clamp( 0, 1 );
	}
}
