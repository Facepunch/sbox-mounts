namespace BlackOps2;

/// <summary>What explosions do to everyone around, on the host.</summary>
static class Blasts
{
	const float BlastPush = 26000, LimbSpeed = 350;

	/// <summary>Hurt everything around, less further out. The one who did it only gets hurt a little, and their friends not at all during rounds.</summary>
	public static void Hurt( Formats.ZoneWeapon gun, GameObject source, GameObject attacker, GameObject weapon, float mostSelfDamage ) =>
		Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, source.WorldPosition, source, attacker, weapon, mostSelfDamage );

	/// <param name="source">What explodes, which doesn't cover anyone.</param>
	public static void Hurt( float radius, float most, float edge, Vector3 at, GameObject source, GameObject attacker, GameObject weapon, float mostSelfDamage )
	{
		var scene = source.Scene;
		ZombiesMode.Get( scene )?.Shatter( at, radius, most, edge );
		var reached = new HashSet<Component.IDamageable>();
		foreach ( var thing in scene.FindInPhysics( new Sphere( at, radius ) ) )
		{
			if ( thing.GetComponentInParent<Component.IDamageable>() is not { } victim )
			{
				// Limbs of those who died before
				if ( thing.GetComponentInParent<ModelPhysics>().IsValid() && thing.GetComponent<Rigidbody>() is { } limb )
					limb.Velocity += (limb.WorldPosition - at).Normal * LimbSpeed * (1 - MathF.Min( 1, limb.WorldPosition.Distance( at ) / radius ));
				continue;
			}
			if ( !reached.Add( victim ) ) continue;
			bool self = attacker.IsValid() && thing.Root == attacker.Root;
			if ( !self && ZombiesMode.Restricts && thing.Root.GetComponentInChildren<PlayerController>().IsValid() ) continue;
			var center = thing.GetBounds().Center;
			float distance = MathF.Min( radius, at.Distance( thing.GetBounds().ClosestPoint( at ) ) );
			var cover = scene.Trace.Ray( at, center ).IgnoreGameObjectHierarchy( source ).IgnoreGameObjectHierarchy( thing.Root ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "playerclip" ).Run();
			if ( cover.Hit ) continue;
			float amount = MathX.Lerp( most, edge, distance / radius );
			if ( self ) amount = MathF.Min( amount, mostSelfDamage ) * (1 - distance / radius);
			var damage = new DamageInfo { Damage = amount, Attacker = attacker, Weapon = weapon, Origin = at, Position = center, Impulse = (center - at).Normal * BlastPush };
			damage.Tags.Add( "explosion" );
			victim.OnDamage( damage );
		}
	}
}
