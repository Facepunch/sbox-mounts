using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class NapalmCanisterPrefab( string mesh, float speed, float toss, Vector3 acceleration, float life, float radius,
	float minimumBounce, float rebound, float spin, float bounceSpin, float spinDamping, int health, float mass, float damage, float momentum, string bounceSound,
	string leak, float pourSpeed, float lift, float variance, int samples, float interval, string trail )
	: Base.WorldModelPrefab( $"models/{mesh}.vmdl", null )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		var round = root.AddComponent<NapalmCanister>();
		round.Speed = speed * Units.InchesPerUnit;
		round.TossZ = toss * Units.InchesPerUnit;
		round.Acceleration = acceleration.WithY( -acceleration.y ) * Units.InchesPerUnit;
		round.Lifetime = life;
		round.Radius = radius * Units.InchesPerUnit;
		root.AddComponent<SphereCollider>().Radius = round.Radius;
		round.LeakPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{leak}" );
		round.PourSpeed = pourSpeed * Units.InchesPerUnit;
		round.PourLift = lift * Units.InchesPerUnit;
		round.PourVariance = variance * Units.InchesPerUnit;
		round.TrailPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{trail}" );
		round.ArcSamples = samples;
		round.DripInterval = interval;
		round.StreamAcceleration = round.LeakPrefab.GetComponentInChildren<Base.StripRenderer>( true ).Effect.ForceDirection;
		round.Health = health;
		round.Mass = mass;
		round.MinimumBounceSpeed = minimumBounce * Units.InchesPerUnit;
		round.Rebound = rebound;
		round.Spin = spin * (360f / 65536);
		round.BounceSpin = bounceSpin * (360f / 65536);
		round.SpinDamping = spinDamping;
		round.Damage = damage;
		round.Momentum = momentum * Units.InchesPerUnit;
		round.BounceSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{bounceSound}.vsnd" );
		round.Blast = GameObject.GetPrefab( $"mount://{Host.Ident}/effects/FX/NapalmExplosion.prefab" );
	}
}
