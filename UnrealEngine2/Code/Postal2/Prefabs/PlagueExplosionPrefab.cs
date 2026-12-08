using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class PlagueExplosionPrefab( float delay, float amount, float radius, float force, float gasDamage, float gasRadius, string[] layers, string sound )
	: ExplosionPrefab( delay, amount, radius, force, layers, [], [], sound, null )
{
	protected override void Configure( GameObject root )
	{
		var cloud = new GameObject( root, true, "Gas" ).AddComponent<RadiusDamage>();
		cloud.DamageOnEnabled = false;
		cloud.PhysicsForceScale = 0;
		cloud.DamageAmount = gasDamage;
		cloud.Radius = gasRadius;
		cloud.DamageTags.Add( "poison" );
		root.GetComponent<Explosion>( true ).DelayedDamage = cloud;
	}
}
