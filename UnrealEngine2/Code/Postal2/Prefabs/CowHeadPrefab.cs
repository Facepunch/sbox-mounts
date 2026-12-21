using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class CowHeadPrefab( string mesh, string[] skins, float radius, float lifetime, float mass,
	float damage, float momentum, float rebound, float minimumBounceSpeed, string bounceSound, float minimumRepeatSoundSpeed,
	string puff, string restingEffect, float cloudRadius, float cloudDamage, string cloudPrefab, float cloudOffset,
	int health, float selfDamageSpeed, string burnSkin, string burst, string burstSound ) : Base.WorldModelPrefab( $"models/{mesh}.vmdl", skins )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "projectile" );
		root.AddComponent<SphereCollider>().Radius = radius;
		var body = root.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.MassOverride = mass;
		body.EnableImpactDamage = false;
		var head = root.AddComponent<ThrownCowHead>();
		head.Damage = damage;
		head.Health = health;
		head.SelfDamageSpeed = selfDamageSpeed;
		head.BurnSkin = Material.Load( $"mount://{Host.Ident}/materials/{burnSkin}.vmat" );
		head.Burst = GameObject.GetPrefab( $"mount://{Host.Ident}/{burst}" );
		head.BurstSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{burstSound}.vsnd" );
		head.Momentum = momentum;
		head.Rebound = rebound;
		head.MinimumBounceSpeed = minimumBounceSpeed;
		head.MinimumRepeatSoundSpeed = minimumRepeatSoundSpeed;
		head.BounceSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{bounceSound}.vsnd" );
		head.ImpactPuff = GameObject.GetPrefab( $"mount://{Host.Ident}/{puff}" );
		head.CloudPrefab = GameObject.GetPrefab( $"mount://{Host.Ident}/{cloudPrefab}" );
		head.CloudOffset = cloudOffset;
		var rest = GameObject.GetPrefab( $"mount://{Host.Ident}/{restingEffect}" ).Clone( Transform.Zero, root );
		rest.NetworkMode = NetworkMode.Snapshot;
		rest.Enabled = false;
		head.RestingCloud = rest.AddComponent<CowHeadCloud>();
		head.RestingCloud.Radius = cloudRadius;
		head.RestingCloud.DamagePerSecond = cloudDamage;
		var expiry = root.AddComponent<TemporaryEffect>();
		expiry.DestroyAfterSeconds = lifetime;
		expiry.WaitForChildEffects = false;
	}
}
