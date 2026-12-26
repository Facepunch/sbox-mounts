using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed partial class Firearm
{
	[Property] public float Penetration { get; set; }
	[Property] public float HeadshotMultiplier { get; set; }
	BulletSurfaces surfaces;

	static readonly TagSet LegTags = ["leg", "left_leg", "right_leg"];

	const int MaxPenetrations = 4;
	const float ExitRange = 90;

	void TraceRound( Ray ray, ref ShotEffect[] volley, ref int count )
	{
		float damage = Ballistics.Damage;
		float range = Ballistics.Range;
		GameObject previous = null;
		for ( int depth = 0; depth <= MaxPenetrations; depth++ )
		{
			var trace = BulletTrace( ray, range, Ballistics.Radius );
			if ( previous.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( previous );
			var hit = trace.Run();
			if ( count == volley.Length ) Array.Resize( ref volley, count * 2 );
			volley[count] = new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface,
				Origin: depth == 0 ? null : ray.Position, NoEvents: count > 0 );
			count++;
			if ( !hit.Hit ) return;

			// Range falloff only applies to the air between penetrations. Find the
			// back face before dealing damage, which can destroy the collider.
			damage *= MathF.Pow( RangeModifier, hit.Distance / 500 );
			range -= hit.Distance;
			// After the fourth barrier CS2 reports only hits still inside its exit search.
			if ( depth == MaxPenetrations - 1 ) range = Math.Min( range, ExitRange );
			var exit = depth < MaxPenetrations ? FindExit( hit, ray.Forward, range, damage ) : default;
			previous = hit.Hitbox is null ? null : hit.GameObject;
			ApplyHit( hit, damage );
			if ( !exit.Hit ) return;

			var thickness = hit.EndPosition.Distance( exit.EndPosition );
			damage = PenetratedDamage( damage, thickness, hit, exit );
			if ( damage < 1 ) return;
			const float clearance = 0.01f;
			range -= thickness + clearance;
			if ( range <= 0 ) return;
			ray = ray with { Position = exit.EndPosition + ray.Forward * clearance };
		}
	}

	// Hit group damage belongs to the victim. Only range and penetration reduce the next hit.
	void ApplyHit( in SceneTraceResult hit, float damage )
	{
		var tags = hit.Hitbox?.Tags;
		// Citizen also tags the neck as head. Preserve the neck hit without a headshot bonus.
		if ( tags?.Has( "neck" ) == true && tags.Has( "head" ) )
		{
			var neck = new TagSet();
			neck.Add( tags );
			neck.Remove( "head" );
			if ( AttackDamageTags is not null ) neck.Add( AttackDamageTags );
			ShootBullet( hit, damage, Ballistics.Force, neck, hitboxTags: false );
			return;
		}

		ShootBullet( hit, damage * DamageScale( tags ), Ballistics.Force );
	}

	float DamageScale( ITagSet tags )
	{
		if ( tags is null || Taser ) return 1;
		// Sandbox already doubles head damage for players and NPCs.
		if ( tags.Has( "head" ) ) return HeadshotMultiplier / 2;
		if ( tags.Has( "stomach" ) ) return 1.25f;
		return tags.HasAny( LegTags ) ? 0.75f : 1;
	}

	SceneTraceResult FindExit( in SceneTraceResult hit, Vector3 direction, float range, float damage )
	{
		if ( hit.StartedSolid || Penetration <= 0 || range <= 0 || damage <= 1 ) return default;

		// Even the least resistant material spends thickness² / 72 damage.
		var limit = Math.Min( Math.Min( range, ExitRange ), MathF.Sqrt( 72 * damage ) );
		var reverse = new Ray( hit.EndPosition + direction * limit, -direction );
		var exit = default(SceneTraceResult);
		foreach ( var candidate in BulletTrace( reverse, limit, 0 ).RunAll() )
		{
			if ( candidate.StartedSolid || candidate.GameObject != hit.GameObject ) continue;
			if ( candidate.Shape != hit.Shape || candidate.Hitbox != hit.Hitbox ) continue;
			if ( candidate.Normal.Dot( direction ) <= 0 ) continue;
			// A map collider can contain multiple disconnected shells.
			if ( !exit.Hit || candidate.Fraction > exit.Fraction ) exit = candidate;
		}
		return exit;
	}

	float PenetratedDamage( float damage, float thickness, in SceneTraceResult hit, in SceneTraceResult exit )
	{
		surfaces ??= GameResource.Load<BulletSurfaces>( $"mount://cs2/{BulletSurfaces.File}" );
		if ( surfaces is null || surfaces.IsError ) return 0;
		var front = surfaces.Resolve( hit.Surface );
		var back = hit.Surface == exit.Surface ? front : surfaces.Resolve( exit.Surface );
		var modifier = (front.Modifier + back.Modifier) * 0.5f;

		if ( modifier < 0.1f ) return 0;

		// Measured with CS2 TraceBullet. Glass and grates change behavior at six
		// units along the ray, including the extra distance on oblique hits.
		var (retained, penetrability) = front.Kind switch
		{
			"G" when thickness < 6 => (0.99999f, 32f),
			"Y" when thickness < 6 => (0.95f, 3f),
			"G" or "W" or "U" when front.Kind == back.Kind => (0.84f, 3f),
			"L" when back.Kind == "L" => (0.84f, 2f),
			_ => (0.84f, modifier)
		};
		return damage * retained - (11.25f / Penetration + thickness * thickness / 24) / penetrability;
	}
}
