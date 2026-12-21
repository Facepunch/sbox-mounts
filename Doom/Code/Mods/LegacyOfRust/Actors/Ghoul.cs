namespace Doom.LegacyOfRust;

public sealed class Ghoul : Beast
{
	protected override int PainTics => 6;
	internal override int Frame( int tic, bool moving )
	{
		if ( PainUntil > 0 ) return PainUntil > 3f / 35 ? 7 : 8;
		if ( AttackStarted is { } elapsed && elapsed < 16f / 35 ) return 3 + (int)(elapsed * 35) / 4;
		return moving ? "ABCB"[tic / 6 % 4] - 'A' : tic / 10 % 2;
	}
}
