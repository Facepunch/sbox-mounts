using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class BoxProjectilePrefab( string mesh, float speed, float toss, float spin, float radius, Vector3 acceleration,
	float life, float damage, float damageRadius, float multiplayerDamage, float momentum, string sound, string color, string contactSkin ) : Base.WorldModelPrefab( $"models/{mesh}.vmdl", [$"materials/ConstantColor/{color}.vmat"] )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		var box = root.AddComponent<LaunchedBox>();
		box.ContactSkin = Material.Load( $"mount://{Host.Ident}/materials/{contactSkin}.vmat" );
		box.Speed = speed * Units.InchesPerUnit;
		box.TossZ = toss * Units.InchesPerUnit;
		box.Spin = spin * (360f / 65536);
		box.Radius = radius * Units.InchesPerUnit;
		box.Acceleration = acceleration.WithY( -acceleration.y ) * Units.InchesPerUnit;
		box.Lifetime = life;
		box.Damage = damage;
		box.DamageRadius = damageRadius * Units.InchesPerUnit;
		box.MultiplayerDamage = multiplayerDamage;
		box.Momentum = momentum * Units.InchesPerUnit;
		box.BounceSound = SoundFile.Load( $"mount://{Host.Ident}/sounds/{sound}.vsnd" );
	}
}
