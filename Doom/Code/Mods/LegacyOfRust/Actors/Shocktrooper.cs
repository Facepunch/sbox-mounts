namespace Doom.LegacyOfRust;

public sealed class Shocktrooper : Beast
{
	protected override int PainTics => 10;

	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return 6;
		if ( AttackStarted is { } elapsed && elapsed < 28f / 35 )
		{
			int attack = (int)(elapsed * 35);
			return attack >= 10 && (attack - 10) % 6 < 2 ? 5 : 4;
		}
		return moving ? tic / 4 % 4 : tic / 10 % 2;
	}
}

public sealed class ShocktrooperRifle : VolleyAttack
{
	protected override int FirstTic => 10;
	protected override int Interval => 6;
}
