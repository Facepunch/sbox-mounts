namespace ModernWarfareTwo;

/// <summary>What explosions do to everyone around, on the host.</summary>
static class Blasts
{
	const float BlastPush = 26000, LimbSpeed = 350, PlayerWidth = 32, PlayerHeight = 64;

	/// <summary>Hurt everything around, less further out.</summary>
	public static void Hurt( Formats.ZoneWeapon gun, GameObject source, GameObject attacker, GameObject weapon, float mostSelfDamage ) =>
		Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, source.WorldPosition, source, attacker, weapon, mostSelfDamage );

	/// <param name="source">What explodes, which doesn't cover anyone.</param>
	public static void Hurt( float radius, float most, float edge, Vector3 at, GameObject source, GameObject attacker, GameObject weapon, float mostSelfDamage )
	{
		var scene = source.Scene;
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
			if ( reached.Contains( victim ) ) continue;
			// What players carry counts as a part of them, which would make them far too big
			var bounds = thing.GetComponentInParent<PlayerController>() is { } player ? BBox.FromPositionAndSize( player.WorldPosition + Vector3.Up * PlayerHeight / 2, new Vector3( PlayerWidth, PlayerWidth, PlayerHeight ) ) : thing.GetBounds();
			var center = bounds.Center;
			float distance = MathF.Min( radius, at.Distance( bounds.ClosestPoint( at ) ) );
			var cover = scene.Trace.Ray( at, center ).IgnoreGameObjectHierarchy( source ).IgnoreGameObjectHierarchy( thing.Root ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "playerclip" ).Run();
			if ( cover.Hit ) continue;
			reached.Add( victim );
			float amount = MathX.Lerp( most, edge, distance / radius );
			if ( attacker.IsValid() && thing.Root == attacker.Root ) amount = MathF.Min( amount, mostSelfDamage );
			var damage = new DamageInfo { Damage = amount, Attacker = attacker, Weapon = weapon, Origin = at, Position = center, Impulse = (center - at).Normal * BlastPush };
			damage.Tags.Add( "explosion" );
			victim.OnDamage( damage );
		}
	}
}
