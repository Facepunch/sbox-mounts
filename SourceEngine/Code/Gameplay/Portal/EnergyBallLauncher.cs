using System;

namespace Source1.Portals;

[Hide]
public sealed class EnergyBallLauncher : Component, IMapInput, IMapOutputs
{
	[Property] public string MountName { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float MinLifeAfterPortal { get; set; }
	[Property] public float RespawnTime { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public bool Disabled { get; set; }
	[Property] public Doo OnPostSpawnBall { get; set; }

	GameObject _ball;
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
		if ( !Networking.IsHost || Disabled || !Automatic || _ball.IsValid() ) return;
		if ( _ball is not null )
		{
			_ball = null;
			if ( RespawnTime < 0 ) Automatic = false;
			_next = RespawnTime;
			return;
		}
		if ( _next <= 0 ) Launch();
	}

	public void Launch()
	{
		if ( !Networking.IsHost || Disabled || _ball.IsValid() || Radius <= 0 || Speed <= 0 ) return;
		_ball = new GameObject( false, "Energy ball" ) { WorldTransform = WorldTransform };
		_ball.Tags.Add( ActivatorFilter.ClassTag + "prop_energy_ball" );
		var sphere = _ball.AddComponent<SphereCollider>();
		sphere.Radius = Radius;
		sphere.Friction = 0;
		sphere.Elasticity = 1;
		var body = _ball.AddComponent<Rigidbody>();
		body.Gravity = false;
		body.LinearDamping = 0;
		body.MassOverride = 1;
		body.CollisionEventsEnabled = true;
		var ball = _ball.AddComponent<EnergyPellet>();
		ball.Launcher = this;
		_ball.Enabled = true;
		body.Velocity = WorldRotation.Forward * Speed;
		_ball.NetworkSpawn();
		RunDoo( OnPostSpawnBall, c => c.SetArgument( "user", _ball ) );
	}
}

[Hide]
public sealed class EnergyPellet : Component, Component.ICollisionListener
{
	[Property] public EnergyBallLauncher Launcher { get; set; }
	TimeUntil _expiry;

	protected override void OnStart()
	{
		if ( !Launcher.IsValid() ) return;
		_expiry = Launcher.Lifetime;
		if ( Application.IsDedicatedServer ) return;
		var effect = GameObject.AddComponent<Hl2.CombineBallEffect>();
		effect.Radius = Launcher.Radius;
		effect.MountName = Launcher.MountName;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy ) return;
		if ( !Launcher.IsValid() || Launcher.Lifetime >= 0 && _expiry <= 0 ) GameObject.Destroy();
	}

	internal void Crossed()
	{
		if ( !Launcher.IsValid() ) return;
		if ( _expiry < Launcher.MinLifeAfterPortal ) _expiry = Launcher.MinLifeAfterPortal;
		var body = GetComponent<Rigidbody>();
		body.Velocity = body.Velocity.Normal * Launcher.Speed;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( IsProxy || !Launcher.IsValid() ) return;
		var normal = collision.Contact.Normal;
		if ( normal.Dot( WorldPosition - collision.Contact.Point ) < 0 ) normal = -normal;
		Hl2.CombineBallEffect.Bounce( collision.Contact.Point, normal, Launcher.MountName );
	}
}
