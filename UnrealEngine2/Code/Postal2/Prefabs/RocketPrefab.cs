using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal class RocketPrefab( string mesh, float radius, Rocket.FlightSettings flight, string blast, string ejectSound, string motorSound,
	string smoke, string fire, string ejectPuff, string burnoutPuff, string[] skins = null, SeekingRocket.Guidance? guidance = null, SeekingRocket.ReboundSettings rebound = default, string bounceSmoke = null, string sparks = null, string bounceSound = null, string riderSound = null ) : Base.WorldModelPrefab( $"models/{mesh}.vmdl", skins, skinned: riderSound is not null )
{
	protected virtual Rocket CreateRocket( GameObject root ) => root.AddComponent<Rocket>();
	internal string ImpactSound { get; init; }

	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "projectile" );
		root.AddComponent<SphereCollider>().Radius = radius;
		var body = root.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		body.Gravity = false;
		body.LinearDamping = 0;
		body.AngularDamping = 0;
		Rocket rocket;
		if ( guidance is { } settings )
		{
			var seeker = root.AddComponent<SeekingRocket>();
			seeker.Settings = settings;
			seeker.Rebound = rebound;
			seeker.BounceSmoke = GameObject.GetPrefab( $"mount://{Host.Ident}/{bounceSmoke}" );
			seeker.BounceSparks = GameObject.GetPrefab( $"mount://{Host.Ident}/{sparks}" );
			seeker.BounceSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{bounceSound}" );
			rocket = seeker;
		}
		else rocket = CreateRocket( root );
		if ( riderSound is not null )
		{
			Sound( riderSound ).Enabled = true;
			rocket.ImpactSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{ImpactSound}" );
		}
		rocket.Flight = flight;
		rocket.ExplosionPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{blast}" );
		rocket.EjectSound = Sound( ejectSound );
		rocket.MotorSound = Sound( motorSound );
		if ( smoke is not null ) rocket.Smoke = Trail( smoke );
		rocket.Fire = Trail( fire );
		if ( ejectPuff is not null ) rocket.EjectPuff = GameObject.GetPrefab( $"mount://{Host.Ident}/{ejectPuff}" );
		if ( burnoutPuff is not null ) rocket.BurnoutPuff = GameObject.GetPrefab( $"mount://{Host.Ident}/{burnoutPuff}" );

		GameObject Trail( string path )
		{
			var trail = GameObject.GetPrefab( $"mount://{Host.Ident}/{path}" ).Clone( Transform.Zero, root );
			trail.NetworkMode = NetworkMode.Snapshot;
			trail.Enabled = false;
			return trail;
		}

		SoundPointComponent Sound( string path )
		{
			if ( path is null ) return null;
			var point = root.AddComponent<SoundPointComponent>();
			point.Enabled = false;
			point.SoundEvent = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{path}" );
			point.Distance = 512 * Units.InchesPerUnit;
			point.DistanceAttenuationOverride = true;
			point.DistanceAttenuation = true;
			point.SoundOverride = true;
			return point;
		}
	}
}
