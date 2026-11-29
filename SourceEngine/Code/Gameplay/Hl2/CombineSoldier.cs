namespace Source1.Hl2;

public sealed class CombineSoldier : CombatNpc
{
	private protected override bool DamageInterruptsSchedule( bool heavy ) =>
		heavy && Weapon?.IsReloading == true || base.DamageInterruptsSchedule( heavy );

	private protected override bool IsHeavyDamage( DamageInfo hit, float amount )
	{
		if ( hit.Tags.Contains( DamageTags.Bullet ) && hit.Weapon.IsValid()
			&& WeaponSetup.PrimaryAmmo( hit.Weapon.GetComponent<BaseCombatWeapon>() )?.ToLowerInvariant() is "ar2" or "357" )
			return true;

		if ( hit.Tags.Contains( "buckshot" ) && amount >= (int)(_skill.Get( "sk_plr_dmg_buckshot", 8 )
			* (int)_skill.Get( "sk_plr_num_shotgun_pellets", 7 ) * 0.5f) )
			return true;

		return base.IsHeavyDamage( hit, amount );
	}
}

public sealed class Metrocop : CombatNpc
{
	private protected override float StartHitGesture( string clip )
	{
		if ( Weapon is Weapon mounted ) mounted.DelayPrimaryFire( 0.5f );
		return base.StartHitGesture( clip );
	}

	private protected override bool IsHeavyDamage( DamageInfo hit, float amount )
		=> hit.Tags.Contains( DamageTags.Bullet ) || base.IsHeavyDamage( hit, amount );
}
