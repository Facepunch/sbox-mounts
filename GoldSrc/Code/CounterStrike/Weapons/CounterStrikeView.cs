namespace GoldSrc.CounterStrike;

[Library]
internal static class CounterStrikeView
{
	// The original viewmodels are authored left-handed. The Elites already have both hands.
	[ConVar( "goldsrc_cs_righthand", ConVarFlags.Saved )]
	public static bool RightHand { get; set; } = true;
}
