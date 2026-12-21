namespace Doom;

public abstract class RocketBoss : FloorBoss
{
	protected override int DeathTics => 110;
	protected override int PainTics => 10;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 6;
		if ( AttackStarted is { } elapsed && elapsed < 66f / 35 )
		{
			int attack = (int)(elapsed * 35);
			return attack < 6 || (attack - 6) % 24 >= 12 ? 4 : 5;
		}
		return moving ? tic / 6 % 4 : tic / 10 % 2;
	}
}

public sealed class Cyberdemon : RocketBoss
{
	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		if ( e.DamageInfo.Tags.Has( "explosion" ) ) e.Cancelled = true;
	}
}

public sealed class CyberdemonLauncher : VolleyAttack
{
	protected override int FirstTic => 6;
	protected override int Interval => 24;
}
