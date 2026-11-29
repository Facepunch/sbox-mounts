using System.Text.RegularExpressions;

namespace CreationEngine;

/// <summary>
/// The animations that an actor gets by with. The game picks them with its behavior graphs, which aren't read,
/// so they're found by what they tend to be called.
/// </summary>
public sealed class SkyrimClips
{
	const int MaxAttacks = 4;

	static readonly string[] IdleNames = ["mt_idle", "mtidle", "idle", "mainidle", "h2hidle", "combatidle", "combat_idle", "ground_combatidle", "ww_idlebase", ".*_idle", "[^_]*idle"];
	static readonly string[] WalkNames = ["walkforward", "mt_walkforward", "mtwalkforward", "mt_forward", "mtforward", "combat_forward", ".*walkforward", "forward_?walk", "(mt_|combat_)?walk_?f", "mtforwardground", "swim_forward", "forward", "trotforward", ".*forward"];
	static readonly string[] RunNames = ["runforward", "mt_runforward", "mtrunforward", "mt_fastforward", "mtfastforward", "combat_fastforward", ".*_runforward", "forward_?run", "(mt_|combat_)?run_?f", "swim_fastforward", ".*fastforward", "forward"];
	static readonly string[] TurnNames = ["turnlooping{0}", "loopturn{0}_180", "(mt_?|ww_|netch_)?turn{0}_?180", "turncanned{0}180", "(mt_?)?turn{0}_?90(loop)?", "turncanned{0}90", "turnl(looping|canned){0}(90)?", "(mt_?|ww_)?turn{0}_?60", "(mt_?|combat_)?turn{0}", "mtturn{0}ground45", "turnlooping{0}combat"];
	static readonly Regex NotAttack = new( "block|stagger|sneak|swim|recoil|equip|turn|bleedout|takeoff|flight|paired|back|idle|start|stop|end|loop|1hm|2hm|2gs|bow|staff|mag|cast|spit|sprint|run|sword|shield|dw|spear|crossbow|intro|mlh|2hw" );

	/// <summary>Where the names of the bones that they move are, or null if they can't be used.</summary>
	public string Bones { get; }

	public string Idle { get; }
	public string Walk { get; }
	public string Run { get; }
	public string TurnLeft { get; }

	/// <summary>Null if it's the other one backwards.</summary>
	public string TurnRight { get; }
	public string[] Attacks { get; } = [];

	public IEnumerable<string> All => new[] { Idle, Walk, Run, TurnLeft, TurnRight }.Concat( Attacks ).Where( x => x is not null ).Distinct();

	/// <summary>The name of an animation that's played backwards.</summary>
	public static string ReverseOf( string path ) => path is null ? null : $"{NameOf( path )}_reversed";

	/// <summary>How far a turn goes. Those that loop don't say.</summary>
	public static float TurnAngle( string path ) => Regex.Match( NameOf( path ), @"\d+" ) is { Success: true } angle ? int.Parse( angle.Value ) : 90;

	/// <summary>The name of an animation, from its path.</summary>
	public static string NameOf( string path ) => path is null ? null : Path.GetFileNameWithoutExtension( path );

	/// <param name="skeletonPath">The actor's skeleton.</param>
	/// <param name="female">Whether to prefer what's made for females.</param>
	/// <param name="files">Every animation there is, by the folder it's in.</param>
	/// <param name="exists">Whether there's a file.</param>
	public SkyrimClips( string skeletonPath, bool female, ILookup<string, string> files, Func<string, bool> exists )
	{
		var assets = Folder( skeletonPath );
		var bones = skeletonPath[..^4] + ".hkx";
		// Variants share the animations of the skeleton they're based on.
		Bones = exists( bones ) ? bones : files[assets].FirstOrDefault();

		var root = assets[(assets.LastIndexOf( '/' ) + 1)..].StartsWith( "character" ) && !assets.EndsWith( "/character" ) ? Folder( assets ) : assets;
		var variant = assets.EndsWith( " wolf" ) ? "_wolf" : "";
		var folder = $"{root}/animations";
		var candidates = files[folder].ToArray();
		var own = files[$"{folder}/{(female ? "female" : "male")}"].ToArray();

		Idle = Find( IdleNames );
		Walk = Find( WalkNames );
		Run = Find( RunNames ) ?? Walk;
		Walk ??= Run;
		TurnLeft = Find( TurnNames.Select( x => string.Format( x, "(l|left)" ) ) );
		TurnRight = Find( TurnNames.Select( x => string.Format( x, "(r|right)" ) ) );
		// Khajiit and Argonians share a folder with those who have no claws.
		bool hasClaws = NameOf( skeletonPath ).Contains( "beast" );
		Attacks = candidates.Where( x => NameOf( x ).Contains( "attack" ) && !NotAttack.IsMatch( NameOf( x ) ) && NameOf( x ).StartsWith( "beast" ) == hasClaws )
			.OrderBy( x => NameOf( x ).Contains( "power" ) ).ThenBy( x => NameOf( x ).Length ).ThenBy( x => x ).Take( MaxAttacks ).ToArray();

		string Find( IEnumerable<string> names )
		{
			foreach ( var name in names )
			{
				var pattern = new Regex( $"^{name}$" );
				string Match( string[] from, string suffix ) => from.Where( x => NameOf( x ).EndsWith( suffix ) && pattern.IsMatch( NameOf( x )[..^suffix.Length] ) )
					.Where( x => !Regex.IsMatch( NameOf( x ), "sneak|special|bleedout|horse|trap|attack|cast|stagger" ) ).OrderBy( x => x.Length ).ThenBy( x => x ).FirstOrDefault();
				if ( (variant.Length > 0 ? Match( candidates, variant ) : null) is { } varied ) return varied;
				if ( (Match( own, "" ) ?? Match( candidates, "" )) is { } found ) return found;
			}
			return null;
		}
	}

	static string Folder( string path ) => path[..path.LastIndexOf( '/' )];
}
