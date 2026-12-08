namespace Source1.Css.Prefabs;

[Library]
public static class Effects
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return Explosion( "css", "explosion", "BaseGrenade.Explode", 350 );
		yield return Explosion( "css", "c4_explosion", "C4.Explode", 1750 );
	}

	internal static EntityDefinition Explosion( string mount, string name, string sound, float radius ) =>
		new( mount, EntityKind.Effect, name, null, null, null )
		{
			Build = p =>
			{
				var radiusDamage = p.Root.AddComponent<RadiusDamage>();
				radiusDamage.Radius = radius;
				radiusDamage.PhysicsForceScale = 1.5f;
				p.Effect<ExplosionEffect>( 3 ).Sound = sound;
			}
		};
}
