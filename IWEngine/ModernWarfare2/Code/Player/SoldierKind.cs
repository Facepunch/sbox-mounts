using System.Text.RegularExpressions;
using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>Whom a soldier fights for.</summary>
public enum Team { None, Allies, Axis }

/// <summary>One of the game's soldiers, put together the way its scripts do.</summary>
/// <param name="Id">The game's name for him, such as "us_army_assault_a".</param>
/// <param name="Set">The soldiers that he belongs to, such as "tf141_desert".</param>
/// <param name="Role">What he is good at, such as "sniper".</param>
/// <param name="Models">His body and his head.</param>
/// <param name="Hands">The arms he sees himself with.</param>
/// <param name="Nation">Whom he fights for, by the first column of the game's table of those.</param>
sealed record SoldierKind( string Id, string Set, string Role, string[] Models, string Hands, string Nation )
{
	const string Scripts = "character/mp_character_", Types = "mptype/mptype_", Heads = "xmodelalias/", Table = "mp/factiontable.csv", Ghillie = "_ghillie_";

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	public Team Team => TeamOf( Nation );
	public string Title => $"{SetTitle} ({RoleTitle})";
	public string SetTitle => Set.Contains( Ghillie ) ? "Ghillie Suits" : $"{NationTitle( Nation )}{Set switch { "tf141_arctic" => ", Arctic", "tf141_desert" => ", Desert", "tf141_forest" => ", Forest", "opforce_arctic" => ", Arctic", "opforce_airborne" => ", Airborne", _ => "" }}";
	string RoleTitle => $"{Role switch { "assault" => "Assault", "smg" => "Submachine Gun", "lmg" => "Light Machine Gun", "shotgun" => "Shotgun", "riot" => "Riot Shield", "sniper" => "Sniper", _ => Role.ToTitleCase() }}{(Number > 0 ? $" {Number + 1}" : "")}";
	/// <summary>Which of those that are good at the same he is.</summary>
	public int Number { get; init; }

	public static Team TeamOf( string nation ) => nation.StartsWith( "opforce" ) || nation == "militia" ? Team.Axis : Team.Allies;

	/// <summary>Something that the game's table says about a side, or null.</summary>
	static string About( string nation, int column ) => Mount?.TableOf( Table )?.FirstOrDefault( x => x[0] == nation )?.ElementAtOrDefault( column ) is { Length: > 0 } found ? found : null;

	/// <summary>The game's own names for the sides, in the player's language.</summary>
	public static string NationTitle( string nation ) => Mount?.TextOf( About( nation, 1 ) )?.Trim() ?? nation;
	/// <summary>The game's colours for the sides.</summary>
	public static Color ColorOf( string nation ) => new( About( nation, 14 ).ToFloat( 0.5f ), About( nation, 15 ).ToFloat( 0.5f ), About( nation, 16 ).ToFloat( 0.5f ) );
	public static string FlagOf( string nation ) => About( nation, 5 ) ?? "faction_128_rangers";
	/// <summary>What the names of everything they say begin with.</summary>
	public static string VoiceOf( string nation ) => About( nation, 7 )?.TrimEnd( '_' ) ?? "US";
	/// <summary>Their music when they start, and when they win.</summary>
	public static string SongOf( string nation ) => About( nation, 8 );
	public static string WinSongOf( string nation ) => About( nation, 9 );
	/// <summary>What glows around the foot of their flag.</summary>
	public static string RingOf( string nation ) => About( nation, 13 );
	public static string FlagModelOf( string nation, bool carried ) => About( nation, carried ? 11 : 10 );
	public static string CrateOf( string nation ) => About( nation, 18 );

	public string ModelPath => $"mount://{GameMount.Id}/soldiers/{Id}.vmdl";
	public string HandsPath => Mount?.FindModel( Hands ) ?? UsualHands;
	/// <summary>The arms of those who have none of their own.</summary>
	public static string UsualHands => Mount?.FindModel( GunKind.Arms );

	public static bool IsScript( string file ) => file.StartsWith( Scripts, StringComparison.OrdinalIgnoreCase ) || file.StartsWith( Types, StringComparison.OrdinalIgnoreCase ) || file.StartsWith( Heads, StringComparison.OrdinalIgnoreCase ) || file.Equals( MapSides.File, StringComparison.OrdinalIgnoreCase );
	/// <summary>Whether a model is a part of someone.</summary>
	public static bool IsPart( string model ) => model.StartsWith( "mp_body_", StringComparison.OrdinalIgnoreCase ) || model.StartsWith( "head_", StringComparison.OrdinalIgnoreCase );

	static string NationOfSet( string set ) => set switch
	{
		"socom" => "socom_141",
		"seal_udt" => "seals_udt",
		"opforce_comp" or "opforce_ghillie_desert" => "opforce_composite",
		"opforce_militia" => "militia",
		"ally_ghillie_urban" => "us_army",
		"opforce_ghillie_arctic" => "opforce_arctic",
		"opforce_ghillie_forest" or "opforce_ghillie_urban" => "opforce_airborne",
		_ when set.StartsWith( "tf141_" ) => set.Replace( "tf141", "socom_141" ),
		_ when set.StartsWith( "ally_ghillie_" ) => set.Replace( "ally_ghillie", "socom_141" ),
		_ => set
	};

	/// <param name="has">Whether the installation has a model.</param>
	public static IEnumerable<SoldierKind> ReadAll( IReadOnlyDictionary<string, string> scripts, Func<string, bool> has )
	{
		int count = 0;
		foreach ( var (file, type) in scripts.Where( x => x.Key.StartsWith( Types, StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x.Key, StringComparer.OrdinalIgnoreCase ) )
		{
			var name = file[Types.Length..^4].ToLowerInvariant();
			var (set, role) = name.Contains( Ghillie ) ? (name, "ghillie") : (name[..name.LastIndexOf( '_' )], name[(name.LastIndexOf( '_' ) + 1)..]);
			int number = 0;
			foreach ( var id in Regex.Matches( type, @"mp_character_(\w+)::main" ).Select( x => x.Groups[1].Value.ToLowerInvariant() ).Distinct() )
			{
				if ( !scripts.TryGetValue( $"{Scripts}{id}.gsc", out var script ) ) continue;
				var text = script[..(script.IndexOf( "precache()" ) is > 0 and var end ? end : script.Length)];
				string first( string pattern ) => Regex.Match( text, pattern + "\\s*\"([^\"]+)\"" ) is { Success: true } found ? found.Groups[1].Value.ToLowerInvariant() : null;
				var body = first( "setModel\\(" );
				var head = first( "attach\\(" );
				// Most have one of several heads
				if ( head is null && Regex.Match( text, @"xmodelalias\\(\w+)::main" ) is { Success: true } list && scripts.TryGetValue( $"{Heads}{list.Groups[1].Value}.gsc", out var names ) )
				{
					var all = Regex.Matches( names, "=\\s*\"([^\"]+)\"" ).Select( x => x.Groups[1].Value.ToLowerInvariant() ).Where( has ).ToArray();
					if ( all.Length > 0 ) head = all[count % all.Length];
				}
				var models = new[] { body, head }.Where( x => x is not null ).ToArray();
				if ( body is null || !models.All( has ) ) continue;
				count++;
				yield return new( id, set, role, models, first( "setViewmodel\\(" ) ?? GunKind.Arms, NationOfSet( set ) ) { Number = number++ };
			}
		}
	}

	/// <summary>What someone with a gun is, like in the game.</summary>
	static string RoleWith( GunKind gun ) => gun?.Weapon switch { { Type: 3 } => "riot", { Class: 1 } => "sniper", { Class: 2 } => "lmg", { Class: 3 } => "smg", { Class: 4 } => "shotgun", _ => "assault" };
	public bool Suits( GunKind gun ) => Role == RoleWith( gun );

	/// <summary>Which of some soldiers goes with a gun, like in the game.</summary>
	/// <param name="pick">Any number, as there are several of most.</param>
	public static SoldierKind Fitting( SoldierKind[] set, GunKind gun, int pick = 0 )
	{
		var fits = set.Where( x => x.Suits( gun ) ).ToArray();
		if ( fits.Length == 0 ) fits = set.Where( x => x.Role == "assault" ).ToArray();
		return fits.Length > 0 ? fits[(pick & int.MaxValue) % fits.Length] : set.FirstOrDefault();
	}
}

/// <summary>Who fights on a map, see <see cref="SoldierKind.Nation"/>.</summary>
/// <param name="Place">What it looks like there, such as "desert".</param>
sealed record MapSides( string Allies, string Axis, string Place )
{
	public const string File = "mp/basemaps.arena";

	public static MapSides Of( GameMount mount, MapKind map )
	{
		var row = (mount.ScriptOf( File ) ?? "").Split( '}' ).FirstOrDefault( x => x.Contains( $"\"{map.Zone}\"" ) ) ?? "";
		string value( string name, string otherwise ) => Regex.Match( row, name + "\\s+\"([^\"]+)\"" ) is { Success: true } found ? found.Groups[1].Value : otherwise;
		return new( value( "allieschar", "us_army" ), value( "axischar", "opforce_composite" ), value( "environment", "urban" ) );
	}

	public string NationOf( Team team ) => team == Team.Axis ? Axis : Allies;

	public SoldierKind[] SoldiersOf( GameMount mount, Team team )
	{
		var own = mount.Soldiers.Where( x => x.Nation == NationOf( team ) && x.Role != "ghillie" ).ToArray();
		return own.Length > 0 ? own : mount.Soldiers.Where( x => x.Team == team ).ToArray();
	}

	/// <summary>The suit of leaves for a sniper there.</summary>
	public SoldierKind GhillieOf( GameMount mount, Team team ) => mount.Soldiers.FirstOrDefault( x => x.Set == $"{(team == Team.Axis ? "opforce" : "ally")}_ghillie_{Place}" );
}

/// <summary>Puts a soldier together from the models of a map that he is on.</summary>
sealed class SoldierLoader( SoldierKind who ) : ResourceLoader<GameMount>, IPrepared
{
	(ZoneBone[] Bones, ModelPiece[] Pieces)? _prepared;

	public async Task Prepare()
	{
		await GameTask.RunInThreadAsync( () =>
		{
			if ( Read() is not { } read ) return;
			foreach ( var piece in read.Pieces ) Host.Materials.Prepare( piece.Material );
			_prepared = read;
		} );
		await GameTask.MainThread();
	}

	(ZoneBone[] Bones, ModelPiece[] Pieces)? Read()
	{
		var parts = who.Models.Select( x => (Name: x, Found: Host.FindPart( x )) ).ToArray();
		if ( parts.Any( x => x.Found is null ) ) return null;
		var whole = new GunSkeleton();
		foreach ( var (name, found) in parts ) whole.Add( name, found.Value.Model.Bones, null );
		var pieces = whole.Assemble( name => parts.First( x => x.Name == name ).Found is { } part ? (part.Model.Bones, ModelPiece.Read( Host.GetZone( part.Zone ), part.Model )) : default, [] );
		return (Settle( whole.Bones, Host.SoldierRig.Bones ), pieces);
	}

	/// <summary>Everyone's face has another shape, but the animations only know one of them. Moving the bones to where they are there keeps it as it is.</summary>
	static ZoneBone[] Settle( ZoneBone[] bones, ZoneBone[] rig )
	{
		int head = Array.FindIndex( bones, x => x.Name == "j_head" );
		var own = Array.Find( rig, x => x.Name == "j_head" );
		if ( head < 0 || own.Name is null ) return bones;
		var (place, theirs) = (bones[head].Place(), own.Place());
		for ( int i = 0; i < bones.Length; i++ )
		{
			int above = bones[i].Parent;
			while ( above >= 0 && above != head ) above = bones[above].Parent;
			if ( above != head || Array.Find( rig, x => x.Name == bones[i].Name ) is not { Name: not null } same ) continue;
			var at = place.ToWorld( theirs.ToLocal( same.Place() ) );
			bones[i] = bones[i] with { Qx = at.Rotation.x, Qy = at.Rotation.y, Qz = at.Rotation.z, Qw = at.Rotation.w, X = at.Position.x, Y = at.Position.y, Z = at.Position.z };
		}
		return bones;
	}

	protected override object Load()
	{
		var read = _prepared ?? Read();
		_prepared = null;
		if ( read is not { Pieces.Length: > 0 } source ) return null;
		var builder = Model.Builder.WithName( Path );
		ModelLoader.AddBones( builder, source.Bones );
		var limbs = BodyHitboxes.Measure( source.Bones, source.Pieces );
		BodyHitboxes.AddTo( builder, limbs );
		BodyRagdoll.AddTo( builder, source.Bones, limbs );
		foreach ( var piece in source.Pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		ModelLoader.AddShape( builder, source.Pieces, false );
		return builder.Create();
	}
}
