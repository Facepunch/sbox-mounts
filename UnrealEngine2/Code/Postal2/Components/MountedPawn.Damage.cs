using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public Dictionary<string, float> RegionDamage { get; set; }
	[Property] public float Armor { get; set; }
	[Property] public bool TakesHitsWithoutDamage { get; set; }
	[Property] public float RifleHeadHeight { get; set; }
	[Property] public float RifleHeadScale { get; set; }

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		var info = hit.DamageInfo;
		if ( Complains && hit.AcceptedDamage > 0 ) Vocalize( HurtSounds );
		if ( Immune || (Burning.IsValid() && info.Tags.Has( "burn" ) && (TakesHitsWithoutDamage || info.Weapon != Burning.GameObject)) || ShieldHit( info )
			|| (ShockImmune && info.Tags.Has( "shock" )) || (AnthraxScale <= 0 && info.Tags.Has( "anthrax" )) )
		{
			hit.Cancelled = true;
			return;
		}

		if ( TakesHitsWithoutDamage )
		{
			hit.AcceptedDamage = 0;
			return;
		}

		if ( RegionDamage is not null )
		{
			foreach ( var (tag, scale) in RegionDamage )
			{
				if ( !info.Tags.Has( tag ) && info.Hitbox?.Tags.Has( tag ) != true ) continue;
				hit.AcceptedDamage = (int)(hit.AcceptedDamage * scale);
				break;
			}
		}
		// Player-owned dogs take 35% damage on the original game's normal difficulty.
		var scaleTaken = BiteDamage > 0 && Hero.IsValid() && Hero.GetComponent<PlayerController>().IsValid() ? 0.35f : DamageScale;
		if ( scaleTaken != 1 && hit.AcceptedDamage > 0 )
			hit.AcceptedDamage = System.MathF.Max( 1, (int)(hit.AcceptedDamage * scaleTaken) );
		if ( info.Tags.Has( "burn" ) ) hit.AcceptedDamage *= FireScale;
		if ( IsRifleHeadshot( info ) )
		{
			hit.AcceptedDamage = MaxHealth * RifleHeadScale;
			return;
		}

		var absorbed = ArmorAbsorption( info );
		if ( absorbed > 0 )
			hit.AcceptedDamage = System.MathF.Max( (int)(hit.AcceptedDamage - absorbed), System.MathF.Max( 1, (int)(MaxHealth / 100) ) );
	}

	// Stop shield pellets before the weapon combines damage from the rest of its volley.
	bool IDamageable.OnTraceAttack( in DamageInfo hit ) => ShieldHit( hit );

	static bool ShieldHit( DamageInfo hit ) => hit.Hitbox?.Tags.Has( "shield" ) == true || hit.Tags.Has( "shield" );

	bool IsRifleHeadshot( DamageInfo info ) => info.Tags.Has( "bullet" ) && info.Weapon.IsValid() && info.Weapon.GetComponent<Weapons.Rifle>().IsValid()
			&& info.Attacker.IsValid() && info.Attacker.GetComponent<PlayerController>().IsValid()
			&& RifleHeadHeight > 0 && WorldTransform.PointToLocal( info.Position ).z > RifleHeadHeight;

	float ArmorAbsorption( DamageInfo info )
	{
		if ( Armor <= 0 || info.Damage <= 0 || info.Tags.Has( "head" ) || IsRifleHeadshot( info ) ) return 0;
		float fraction = info.Tags.Has( "bullet" ) || info.Tags.Has( "buckshot" ) ? 0.85f
			: info.Tags.Has( "blunt" ) ? 0.5f : info.Tags.Has( "blast" ) || info.Tags.Has( "explosion" ) ? 0.45f
			: info.Tags.Has( "slash" ) || info.Tags.Has( "kick" ) ? 1 : 0;
		return info.Damage * fraction;
	}
}
