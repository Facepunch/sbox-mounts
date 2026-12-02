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
	TimeUntil _nextPainSound;
	bool _saidLightPain, _saidHeavyPain;

	private protected override void PlayDamageVoice( DamageInfo hit, bool heavy, GameObject instigator )
	{
		if ( _nextPainSound > 0 || MaxHealth <= 0 ) return;
		_nextPainSound = 1;
		var ratio = Health / MaxHealth;
		var group = "METROPOLICE_PAIN";
		if ( ratio < 0.25f && !_saidHeavyPain )
		{
			_saidHeavyPain = _saidLightPain = true;
			group = "METROPOLICE_PAIN_HEAVY";
		}
		else if ( ratio > 0.8f && !_saidLightPain )
		{
			_saidLightPain = true;
			group = "METROPOLICE_PAIN_LIGHT";
		}

		NpcVoice.PlaySentence( this, group );
	}

	private protected override float StartHitGesture( string clip )
	{
		if ( Weapon is Weapon mounted ) mounted.DelayPrimaryFire( 0.5f );
		return base.StartHitGesture( clip );
	}

	private protected override bool IsHeavyDamage( DamageInfo hit, float amount )
		=> hit.Tags.Contains( DamageTags.Bullet ) || base.IsHeavyDamage( hit, amount );
}
