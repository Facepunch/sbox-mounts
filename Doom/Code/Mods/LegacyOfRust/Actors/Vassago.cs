namespace Doom.LegacyOfRust;

public sealed class Vassago : FloorBoss
{
	protected override int DeathTics => 48;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 8;
		if ( AttackStarted is { } elapsed && elapsed < 24f / 35 )
		{
			int frame = (int)(elapsed * 35);
			return frame < 8 ? 4 : frame < 12 ? 5 : frame < 16 ? 6 : 7;
		}
		return moving ? tic / 6 % 4 : tic / 10 % 2;
	}

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		base.OnDamaging( hit );
		if ( hit.DamageInfo.Weapon.IsValid() && hit.DamageInfo.Weapon.GetComponent<BurningImpact>() is { Incinerator: false } ) hit.Cancelled = true;
	}
}
