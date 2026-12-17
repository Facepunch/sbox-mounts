namespace Source1.BlackMesa.Prefabs;

/// <summary>The blast of Black Mesa's rockets and grenades, from the game's own explosion particles and sounds.</summary>
[Library]
public static class Effects
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return new( "bms", EntityKind.Effect, "explosion", null, null, null )
		{
			Build = p =>
			{
				var mountedEffect = p.Effect<MountedEffect>( 3 );
				mountedEffect.Particle = "grenade_explosion_01";
				var radiusDamage = p.Root.AddComponent<RadiusDamage>();
				radiusDamage.Radius = 250;
				radiusDamage.PhysicsForceScale = 1.5f;
			}
		};
	}
}
