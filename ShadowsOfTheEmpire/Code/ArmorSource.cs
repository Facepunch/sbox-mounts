using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal static class ArmorSource
{
	internal const string Flight = "sote_flight";
	internal const string Seeker = "sote_player_seeker";

	internal static void FlightHit( Component.IDamageable victim, DamageInfo info, float worldDamage )
	{
		if ( victim is HothZone or HothScout or ScoutLegs or Snowspeeder )
			info.Tags.Add( Flight );
		else if ( victim is not (HothGun or HothWing or ProbeDroid) )
			info.Damage = worldDamage;
		victim.OnDamage( info );
	}

	// Stock Explosion.Spawn sets RadiusDamage.Ignore to the projectile before
	// enabling the blast. It does not forward the launcher's weapon component.
	// The mount cannot statically reference the gameplay assembly.
	internal static bool Rocket( in DamageInfo hit, Collider hull, float full, ref BlastCredit credit, out float damage )
	{
		damage = 0;
		if ( hit.Tags.Has( Seeker ) ) { damage = full; return true; }
		if ( !hit.Weapon.IsValid() ) return false;
		if ( hit.Tags.Has( "impact" ) && IsRocket( hit.Weapon ) )
		{
			credit.Contact( hit.Weapon.Id, full );
			return true;
		}
		if ( hit.Weapon.GetComponent<RadiusDamage>() is not {} blast || blast.Ignore is not {} source ||
			!float.IsFinite( blast.DamageAmount ) || blast.DamageAmount <= 0 ) return false;
		if ( !IsRocket( source ) ) return credit.Counted( source.Id );
		float fraction = 1;
		if ( !credit.Direct( source.Id, full ) )
		{
			// RadiusDamage uses the receiver's transform origin. The DATA03
			// upper shield starts 360 units above it, outside the 256-unit
			// blast. Keep the native occlusion gate and linear falloff but
			// measure the gap between the rocket capsule and the armor.
			if ( !hull.IsValid() || !hull.Enabled || !float.IsFinite( blast.Radius ) || blast.Radius <= 0 ) return true;
			var point = hull.FindClosestPoint( hit.Origin );
			var shell = blast.Ignore.GetComponent<CapsuleCollider>();
			var nearest = shell.IsValid() ? shell.FindClosestPoint( point ) : hit.Origin;
			float gap = point.Distance( nearest );
			if ( !float.IsFinite( gap ) ) return true;
			fraction = Math.Clamp( 1 - gap / blast.Radius, 0, 1 );
		}
		damage = credit.Add( source.Id, full * fraction );
		return true;
	}

	static bool IsRocket( GameObject source )
	{
		if ( !source.IsValid() ) return false;
		foreach ( var part in source.GetComponents<Component>() )
			if ( part.GetType().Name == "RpgProjectile" ) return true;
		return false;
	}

	internal static float SpeederLoss( in DamageInfo hit, Collider hull, ref BlastCredit credit )
	{
		if ( hit.Tags.Has( Flight ) ) return hit.Damage * VehicleCombat.SpeederRatio;
		return Rocket( hit, hull, 125, ref credit, out float damage ) ? damage : hit.Damage;
	}

	// A direct seeker hit owns the entire loss on that hull. Other targets
	// still receive the usual type 7 area effect.
	internal static Guid Hull( Component.IDamageable victim ) => victim switch
	{
		HothZone z when z.Owner.IsValid() => z.Owner.Id,
		EchoZone z when z.Owner.IsValid() => z.Owner.Id,
		ScoutLegs legs when legs.Owner.IsValid() => legs.Owner.Id,
		HothScout scout => scout.Id,
		Snowspeeder ship => ship.Id,
		_ => Guid.Empty
	};
}
