using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FlameProjectilePrefab( string effect, string ground, float growth, float speed, float radius, float damage, float multiplayerDamage, float momentum ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Flame" ) { NetworkMode = NetworkMode.Object };
			var projectile = root.AddComponent<FlameProjectile>();
			projectile.Fire = GameObject.GetPrefab( $"mount://{Host.Ident}/{effect}" );
			projectile.GroundFire = GameObject.GetPrefab( $"mount://{Host.Ident}/{ground}" );
			var emitter = projectile.Fire.GetComponentInChildren<ParticleEmitter>( true );
			var particles = projectile.Fire.GetComponentInChildren<ParticleEffect>( true );
			projectile.Lifetime = emitter.Duration.ConstantValue + particles.Lifetime.Constants.y;
			projectile.Growth = growth;
			projectile.Speed = speed * Units.InchesPerUnit;
			projectile.Radius = radius * Units.InchesPerUnit;
			projectile.Damage = damage;
			projectile.MultiplayerDamage = multiplayerDamage;
			projectile.Momentum = momentum * Units.InchesPerUnit;
		}
		return builder.Create();
	}
}
