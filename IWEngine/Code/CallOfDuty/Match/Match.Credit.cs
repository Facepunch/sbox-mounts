using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty;

// Who this mount is from. It shows the first time that someone gets the captain, and for those who know what to type in the lobby
public sealed partial class Match
{
	const string Secret = "SPYRO", CreditSound = "MP_announcer_allies_win";
	const float CreditTime = 8;

	int _typed;
	RealTimeSince _sinceCredit = CreditTime;
	/// <summary>Whether this player got to see it since the game was started.</summary>
	static bool _saluted;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Salute( PlayerController player )
	{
		if ( _saluted || Current is not { } match || !player.IsValid() || player.IsProxy ) return;
		_saluted = true;
		match._sinceCredit = 0;
	}

	void ReadSecret()
	{
		if ( Input.Keyboard.Pressed( Secret[_typed].ToString() ) ) _typed++;
		if ( _typed < Secret.Length ) return;
		_typed = 0;
		_sinceCredit = 0;
		Mount?.Sounds?.PlayFlat( CreditSound );
	}

	void DrawCredit( Painter hud, GameMount mount, float middle )
	{
		if ( _sinceCredit > CreditTime ) return;
		float seen = MathF.Min( 1, MathF.Min( _sinceCredit * 2, CreditTime - _sinceCredit ) ), x = Screen.Width / 2, y = middle * Unit;
		Picture( hud, "gfx/hud/allied_icon", new Rect( x - 14 * Unit, y - 44 * Unit, 28 * Unit, 28 * Unit ), Color.White.WithAlpha( seen ) );
		Write( hud, mount, "Cpt. Spyro", x, y, 22 * Unit, Gold.WithAlpha( seen ), 0.5f );
		Write( hud, mount, "commanded the making of this mount", x, y + 18 * Unit, 13 * Unit, Color.White.WithAlpha( seen ), 0.5f );
	}
}
