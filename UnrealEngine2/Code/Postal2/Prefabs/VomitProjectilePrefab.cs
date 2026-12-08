using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class VomitProjectilePrefab( string mesh, float scale, float radius, float maximumSpeed, Vector3 acceleration, float spin, float lifetime, string trail, string blast, SplatSetup splat )
	: Base.WorldModelPrefab( $"models/{mesh}.vmdl", null, new Transform( Vector3.Zero, Rotation.Identity, scale ) )
{
	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		var spit = root.AddComponent<VomitProjectile>();
		spit.Radius = radius * Units.InchesPerUnit;
		spit.MaximumSpeed = maximumSpeed * Units.InchesPerUnit;
		if ( splat is not null ) spit.Splat = splat.Load( Host.Ident );
		spit.Gravity = acceleration * Units.InchesPerUnit;
		spit.Spin = spin * (360f / 65536);
		spit.Blast = GameObject.GetPrefab( $"mount://{Host.Ident}/{blast}" );
		// Sandbox scenes can have an open void. Retire missed shots using the package's base projectile lifetime.
		var cleanup = root.AddComponent<TemporaryEffect>();
		cleanup.DestroyAfterSeconds = lifetime;
		cleanup.WaitForChildEffects = false;
		root.AddComponent<SphereCollider>().Radius = spit.Radius;
		GameObject.GetPrefab( $"mount://{Host.Ident}/{trail}" ).Clone( Transform.Zero, root ).NetworkMode = NetworkMode.Snapshot;
	}
}
