using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IdTech3.jedi;

public enum JediSaberStyle
{
	Fast = 1, Medium, Strong
}
public enum JediSaberColor
{
	Blue, Green, Red, Orange, Yellow, Purple
}

/// <summary>Single-blade data from installed .sab files; MP damage from w_saber.c.</summary>
public sealed record JediSaberDefinition( string Model, float Length, float Radius, string OnSound, string LoopSound, string OffSound, bool ReturnDamage = false, string SpinSound = "sound/weapons/saber/saberspin.wav" )
{
	public static JediSaberDefinition Load( JediAcademyMount mount, string hilt )
	{
		if ( hilt != "Kyle" && !Enumerable.Range( 1, 9 ).Any( i => hilt == $"single_{i}" ) )
			hilt = "Kyle";
		var path = hilt == "Kyle" ? "ext_data/sabers/sabers.sab" : $"ext_data/sabers/{hilt}.sab";
		string text = Encoding.UTF8.GetString( mount.ReadFile( path ) );
		text = Regex.Replace( text, @"/\*[\s\S]*?\*/|//[^\r\n]*", "" );
		var block = Regex.Match( text, @"(?im)^\s*" + Regex.Escape( hilt ) + @"\s*\{([^}]*)\}" ).Groups[1].Value;
		var fields = Regex.Matches( block, "(?m)^\\s*(\\w+)\\s+(\"[^\"]*\"|\\S+)" ).ToDictionary( m => m.Groups[1].Value, m => m.Groups[2].Value.Trim( '"' ), StringComparer.OrdinalIgnoreCase );
		float Number( string name, float fallback ) => fields.TryGetValue( name, out var value ) && float.TryParse( value, NumberStyles.Float, CultureInfo.InvariantCulture, out float n ) ? n : fallback;
		return new( fields.GetValueOrDefault( "saberModel", "models/weapons2/saber/saber_w.glm" ), Math.Clamp( Number( "saberLength", 32 ), 4, 64 ), Math.Clamp( Number( "saberRadius", 3 ), .25f, 8 ),
			fields.GetValueOrDefault( "soundOn", "sound/weapons/saber/saberon.wav" ), fields.GetValueOrDefault( "soundLoop", "sound/weapons/saber/saberhum4.wav" ), fields.GetValueOrDefault( "soundOff", "sound/weapons/saber/saberoff.wav" ), Number( "returnDamage", 0 ) != 0, fields.GetValueOrDefault( "spinSound", "sound/weapons/saber/saberspin.wav" ) );
	}
}

public static class JediSaberRules
{
	[SkipHotload] public static readonly string[] Cuts = ["t__b_", "tr_bl", "tl_br", "_r__l", "_l__r", "br_tl", "bl_tr"];
	public static string AttackSequence( JediSaberStyle style, int cut ) => $"both_a{Math.Clamp( (int)style, 1, 3 )}_{Cuts[Math.Clamp( cut, 0, Cuts.Length - 1 )]}";
	// saberMoveData: start quadrant -> attack -> end quadrant back to S1.
	[SkipHotload] private static readonly string[] Starts = ["t_", "tr", "tl", "_r", "_l", "br", "bl"];
	[SkipHotload] private static readonly string[] Ends = ["b_", "bl", "br", "_l", "_r", "tl", "tr"];
	public static string StartSequence( JediSaberStyle style, int cut ) => $"both_s{Math.Clamp( (int)style, 1, 3 )}_s1_{Starts[Math.Clamp( cut, 0, 6 )]}";
	public static string ReturnSequence( JediSaberStyle style, int cut ) => $"both_r{Math.Clamp( (int)style, 1, 3 )}_{Ends[Math.Clamp( cut, 0, 6 )]}_s1";
	internal static string StartQuadrant( int cut ) => Starts[cut];

	public static string ChainSequence( JediSaberStyle style, int previousCut, int nextCut )
	{
		var from = Ends[previousCut];
		var to = Starts[nextCut];
		if ( from == to )
			return null;

		// In the MP transition table, bottom uses the bottom-right row except for BR itself.
		if ( from == "b_" )
			from = to == "br" ? "bl" : "br";

		return $"both_t{(int)style}_{from}_{to}";
	}

	// BG_SpinningSaberAnim: these authored transitions move the entire body.
	public static bool IsSpinningTransition( string sequence ) => sequence is
		"both_t1_br_bl" or "both_t1__r__l" or "both_t1__r_bl" or "both_t1_tr_bl" or
		"both_t1_br_tl" or "both_t1_br__l" or "both_t1_tl_br" or "both_t1__l_br" or
		"both_t1__l__r" or "both_t1_bl_br" or "both_t1_bl__r" or "both_t1_bl_tr" or
		"both_t2_br__l" or "both_t2_br_bl" or "both_t2__r_bl" or "both_t2__l_br" or
		"both_t2_bl_br" or "both_t2_bl__r" or
		"both_t3_br__l" or "both_t3_br_bl" or "both_t3__r_bl" or "both_t3__l_br" or
		"both_t3_bl_br" or "both_t3_bl__r";

	public static int SelectCut( Vector3 move ) => move.y < -10 ? move.x > 10 ? 2 : move.x < -10 ? 6 : 4
		: move.y > 10 ? move.x > 10 ? 1 : move.x < -10 ? 5 : 3 : 0;

	public static int Damage( JediSaberStyle style, float progress, bool saberOpponent )
	{
		int damage = style == JediSaberStyle.Strong ? Math.Clamp( (int)(120 * (1 - MathF.Abs( 2 * progress - 1 ))), 2, 120 ) : style == JediSaberStyle.Medium ? 60 : 35;
		return saberOpponent ? damage : (int)(damage * 1.5f);
	}
	public static Color Color( JediSaberColor color ) => color switch { JediSaberColor.Red => global::Color.Red, JediSaberColor.Green => global::Color.Green, JediSaberColor.Orange => new Color( 1, .4f, .05f ), JediSaberColor.Yellow => global::Color.Yellow, JediSaberColor.Purple => new Color( .7f, .1f, 1 ), _ => new Color( .1f, .3f, 1 ) };
	public static Vector3 Closest( Vector3 point, Vector3 start, Vector3 end )
	{
		var delta = end - start;
		return start + delta * Math.Clamp( (point - start).Dot( delta ) / Math.Max( delta.LengthSquared, .0001f ), 0, 1 );
	}
}
