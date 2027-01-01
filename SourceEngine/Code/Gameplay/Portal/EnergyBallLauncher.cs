using System;

namespace Source1.Portals;

[Hide]
public sealed class EnergyBallLauncher : Component, IMapInput, IMapOutputs
{
	[Property] public float Radius { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float MinLifeAfterPortal { get; set; }
	[Property] public float RespawnTime { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public bool Disabled { get; set; }
	[Property] public Doo OnPostSpawnBall { get; set; }

	GameObject _automaticBall;
	TimeUntil _next;

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnPostSpawnBall = output( "OnPostSpawnBall", true );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" => this.Call( nameof( TurnOn ) ),
		"disable" => this.Call( nameof( TurnOff ) ),
		"launchball" => this.Call( nameof( Launch ) ),
		_ => null
	};

	public void TurnOn() => Disabled = false;
	public void TurnOff() => Disabled = true;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Disabled || !Automatic || _automaticBall.IsValid() ) return;
		if ( _automaticBall is not null )
		{
			_automaticBall = null;
			if ( RespawnTime < 0 ) Automatic = false;
			_next = RespawnTime;
			return;
		}
		if ( _next <= 0 ) _automaticBall = SpawnBall();
	}

	// LaunchBall is independent of the automatic respawn cycle. A rotating
	// launcher can fire in its next direction while the previous pellet is live.
	public void Launch() => SpawnBall();

	GameObject SpawnBall()
	{
		if ( !Networking.IsHost || Disabled || Radius <= 0 || Speed <= 0 ) return null;
		var projectile = new GameObject( false, "Energy ball" ) { WorldTransform = WorldTransform };
		projectile.Tags.Add( EnergyPellet.ClassTag );
		var sphere = projectile.AddComponent<SphereCollider>();
		sphere.Radius = Radius;
		sphere.Friction = 0;
		sphere.Elasticity = 1;
		var body = projectile.AddComponent<Rigidbody>();
		body.Gravity = false;
		body.LinearDamping = 0;
		body.MassOverride = 1;
		body.CollisionEventsEnabled = true;
		body.EnableImpactDamage = false;
		var ball = projectile.AddComponent<EnergyPellet>();
		ball.Launcher = this;
		projectile.Enabled = true;
		body.Velocity = WorldRotation.Forward * Speed;
		projectile.NetworkSpawn();
		RunDoo( OnPostSpawnBall, c => c.SetArgument( "user", GameObject ) );
		return projectile;
	}
}

[Hide]
public sealed class EnergyPellet : Component, Component.ICollisionListener
{
	internal const string ClassTag = ActivatorFilter.ClassTag + "prop_energy_ball";
	[Property] public EnergyBallLauncher Launcher { get; set; }
	TimeUntil _expiry;

	protected override void OnStart()
	{
		if ( !Launcher.IsValid() ) return;
		PortalSurface.InstallCollisionRules( Scene );
		_expiry = Launcher.Lifetime;
		if ( Application.IsDedicatedServer ) return;
		var effect = GameObject.AddComponent<Hl2.CombineBallEffect>();
		effect.Radius = Launcher.Radius;
		effect.MountName = "portal";
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( !Launcher.IsValid() ) GameObject.Destroy();
		else if ( Launcher.Lifetime >= 0 && _expiry <= 0 ) Explode();
	}

	internal void Crossed()
	{
		if ( !Launcher.IsValid() ) return;
		if ( _expiry < Launcher.MinLifeAfterPortal ) _expiry = Launcher.MinLifeAfterPortal;
		RestoreSpeed();
	}

	void RestoreSpeed()
	{
		var body = GetComponent<Rigidbody>();
		body.Velocity = body.Velocity.Normal * Launcher.Speed;
	}

	void Explode()
	{
		ExplosionEffect( WorldPosition, Launcher.Radius );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ExplosionEffect( Vector3 position, float radius )
	{
		Hl2.CombineBallEffect.Explode( position, radius, "portal" );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !Launcher.IsValid() ) return;
		var player = collision.Other.GameObject?.GetComponentInParent<PlayerController>();
		if ( player.IsValid() )
		{
			var hit = new DamageInfo( 1500, Launcher.GameObject, GameObject )
			{
				Origin = WorldPosition,
				Position = collision.Contact.Point
			};
			hit.Tags.Add( "energy" );
			hit.Tags.Add( "combineball" );
			player.GetComponentInParent<IDamageable>()?.OnDamage( hit );
			Explode();
			return;
		}

		// A deflection off a moving cube changes direction but keeps the launch speed.
		RestoreSpeed();
		var normal = collision.Contact.Normal;
		if ( normal.Dot( WorldPosition - collision.Contact.Point ) < 0 ) normal = -normal;
		Hl2.CombineBallEffect.Bounce( collision.Contact.Point, normal, "portal" );
	}
}
