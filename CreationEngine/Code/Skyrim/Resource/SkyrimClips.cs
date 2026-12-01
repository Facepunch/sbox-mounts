using System.Text.RegularExpressions;
using CreationEngine.Formats;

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

	// With a weapon out.
	static readonly string[] ArmedIdleNames = ["_?idle", "_?combatidle"];
	static readonly string[] ArmedWalkNames = ["_?walkforward", "_?forward", "_?walkf"];
	static readonly string[] ArmedRunNames = ["_?runforward", "_?fastforward", "_?runf"];
	static readonly string[] ArmedTurnNames = ["_?turn{0}_?180", "_?turn{0}_?90", "_?turn{0}"];
	static readonly Regex NotArmedAttack = new( "block|stagger|sneak|recoil|intro|sprint|lefthand|combo|walk|run|stab|back|bwd|diagonal|power.*(left|right|fwd)" );

	readonly string[] candidates, dlcCandidates;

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
	public static float TurnAngle( string path ) => Regex.Match( NameOf( path ), @"\d+(?!.*\d)" ) is { Success: true } angle ? int.Parse( angle.Value ) : 90;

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
		candidates = files[folder].ToArray();
		dlcCandidates = files[$"{folder}/dlc01"].ToArray();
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

	/// <summary>
	/// What's different about an actor that has a weapon out, or null if nothing is.
	/// </summary>
	public SkyrimArmedClips FindArmed( WeaponForm weapon )
	{
		var type = weapon.Type;
		if ( weapon.IsRanged )
			return FindRanged( type, SkyrimArms.IsDwarven( weapon ) );

		// Swords with two hands have animations of their own for some, and share those of axes or lend them for others.
		string[] styles = type switch
		{
			SkyrimWeaponType.Greatsword => ["2gs", "2hm", "spear"],
			SkyrimWeaponType.BattleAxe => ["2hw", "2hm"],
			_ => ["1hm", "spear"],
		};

		string Find( IEnumerable<string> names ) => styles
			.SelectMany( style => names.Select( name => new Regex( $"^{style}{name}$" ) ) )
			.Select( pattern => candidates.FirstOrDefault( x => pattern.IsMatch( NameOf( x ) ) ) )
			.FirstOrDefault( x => x is not null );
		string[] FindAttacks( string style ) => candidates.Where( x => Regex.IsMatch( NameOf( x ), $"^{style}_?.*attack" ) && !NotArmedAttack.IsMatch( NameOf( x ) ) )
			.OrderBy( x => NameOf( x ).Contains( "power" ) ).ThenBy( x => NameOf( x ).Length ).ThenBy( x => x ).Take( MaxAttacks ).ToArray();

		var attacks = styles.Select( FindAttacks ).FirstOrDefault( x => x.Length > 0 );
		if ( attacks is null )
			return null;
		return new SkyrimArmedClips(
			Find( ArmedIdleNames ) ?? Idle,
			Find( ArmedWalkNames ) ?? Walk,
			Find( ArmedRunNames ) ?? Run,
			Find( ArmedTurnNames.Select( x => string.Format( x, "(l|left)" ) ) ) ?? TurnLeft,
			Find( ArmedTurnNames.Select( x => string.Format( x, "(r|right)" ) ) ) ?? TurnRight,
			attacks );
	}

	SkyrimArmedClips FindRanged( SkyrimWeaponType type, bool isDwarven )
	{
		var style = type switch { SkyrimWeaponType.Bow => "bow", SkyrimWeaponType.Crossbow => "crossbow", _ => "(staffright|staff)" };
		var suffix = isDwarven ? "(dwarven)?" : "";
		// Those of a DLC are in a folder of their own.
		string Find( params string[] names ) => names.Select( name => new Regex( $"^{name}$" ) )
			.Select( pattern => candidates.Concat( dlcCandidates ).Where( x => pattern.IsMatch( NameOf( x ) ) ).OrderByDescending( x => NameOf( x ).Length ).FirstOrDefault() )
			.FirstOrDefault( x => x is not null );

		string[] names = type == SkyrimWeaponType.Staff
			? ["stfmagicright_precharge|stafffireforgetintro", "stfmagicright_readyloop|stafffireforget", "stfmagicright_release|stafffireforgetoutro"]
			: [$"{style}_?(drawlight|draw|aim{suffix})", $"{style}_?(idledrawn{suffix}|drawidle)", $"{style}_?(drawn)?release{suffix}"];
		if ( Find( names[0] ) is not { } draw || Find( names[1] ) is not { } hold || Find( names[2] ) is not { } release )
			return null;

		return new SkyrimArmedClips(
			Find( $"{style}_?idleheld", $"{style}_?idle" ) ?? Idle,
			Find( $"{style}_?walkforward", $"{style}_?forward" ) ?? Walk,
			Find( $"{style}_?runforward", $"{style}_?fastforward" ) ?? Run,
			TurnLeft, TurnRight, Attacks ) { Ranged = new SkyrimRangedClips( draw, hold, release ) };
	}

	static string Folder( string path ) => path[..path.LastIndexOf( '/' )];
}

/// <summary>
/// The animations of someone who shoots.
/// </summary>
/// <param name="Draw">Of making it ready.</param>
/// <param name="Hold">Of holding on to it, over and over.</param>
/// <param name="Release">Of letting it go.</param>
public sealed record SkyrimRangedClips( string Draw, string Hold, string Release )
{
	/// <summary>Of doing nothing with it, for players.</summary>
	public string Idle { get; init; }

	/// <summary>Those of bows, which are called the same for what's seen in first and in third person.</summary>
	/// <param name="path">The path of an animation, by its name.</param>
	public static SkyrimRangedClips Bow( Func<string, string> path ) => new( path( "bow_drawlight" ), path( "bow_idledrawn" ), path( "bow_release" ) ) { Idle = path( "bow_idleheld" ) };

	/// <summary>Those of crossbows, likewise.</summary>
	/// <param name="path">The path of an animation, by its name.</param>
	/// <param name="isDwarven">Whether it's one of those that are held like no others are.</param>
	public static SkyrimRangedClips Crossbow( Func<string, string> path, bool isDwarven )
	{
		var suffix = isDwarven ? "dwarven" : "";
		return new( path( $"dlc01/crossbow_aim{suffix}" ), path( $"dlc01/crossbow_idledrawn{suffix}" ), path( $"dlc01/crossbow_release{suffix}" ) ) { Idle = path( "dlc01/crossbow_idleheld" ) };
	}

	/// <summary>Those of staffs, likewise.</summary>
	/// <param name="path">The path of an animation, by its name.</param>
	/// <param name="isContinuous">Whether it goes on for as long as it's held.</param>
	public static SkyrimRangedClips Staff( Func<string, string> path, bool isContinuous )
	{
		var (draw, hold) = isContinuous ? ("preaimcon", "aimconloop") : ("precharge", "readyloop");
		return new( path( $"stfmagicright_{draw}" ), path( $"stfmagicright_{hold}" ), path( "stfmagicright_release" ) ) { Idle = path( "staffright_idle" ) };
	}
}

/// <summary>
/// The animations of a player who swings a weapon, which are called the same for what's seen in first and in third person.
/// </summary>
/// <param name="Idle">Of doing nothing with it.</param>
/// <param name="Attacks">Of swinging it one way and then the other.</param>
/// <param name="Power">Of swinging it harder.</param>
/// <param name="IsTwoHanded">Whether it takes both hands.</param>
public sealed record SkyrimMeleeClips( string Idle, string[] Attacks, string Power, bool IsTwoHanded )
{
	const string OneHanded = "1hm", Greatsword = "2hm", BattleAxe = "2hw";

	/// <summary>Those that aren't of doing nothing.</summary>
	public string[] All => [.. Attacks, Power];

	/// <summary>What the names of those for a kind of weapon start with.</summary>
	public static string StyleOf( SkyrimWeaponType type ) => type switch
	{
		SkyrimWeaponType.Greatsword => Greatsword,
		SkyrimWeaponType.BattleAxe => BattleAxe,
		_ => OneHanded
	};

	/// <param name="path">The path of an animation, by its name.</param>
	/// <param name="style">What their names start with.</param>
	public static SkyrimMeleeClips Find( Func<string, string> path, string style ) =>
		new( path( $"{style}_idle" ), [path( $"{style}_attackright" ), path( $"{style}_attackleft" )], path( $"{style}_attackpower" ), style is Greatsword or BattleAxe );
}

/// <summary>
/// The animations of an actor that has a weapon out.
/// </summary>
public sealed record SkyrimArmedClips( string Idle, string Walk, string Run, string TurnLeft, string TurnRight, string[] Attacks )
{
	/// <summary>Those of shooting, or null if it doesn't.</summary>
	public SkyrimRangedClips Ranged { get; init; }

	public IEnumerable<string> All => new[] { Idle, Walk, Run, TurnLeft, TurnRight, Ranged?.Draw, Ranged?.Hold, Ranged?.Release }.Concat( Attacks ).Where( x => x is not null ).Distinct();

	/// <summary>Whether one of them only plays once.</summary>
	public bool IsOnce( string path ) => Attacks.Contains( path ) || path == Ranged?.Draw || path == Ranged?.Release;
}
