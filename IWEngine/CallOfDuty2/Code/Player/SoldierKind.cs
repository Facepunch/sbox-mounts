using System.Text.RegularExpressions;

namespace CallOfDuty2;

/// <summary>Whom a soldier fights for.</summary>
public enum Team { None, Allies, Axis }

/// <summary>One of the game's soldiers, put together the way its scripts do.</summary>
/// <param name="Id">The game's name for him, such as "american_normandy_braeburn", or with a number for those who are one of many.</param>
/// <param name="Models">His body, head, helmet and gear.</param>
/// <param name="Hands">The arms he sees himself with.</param>
sealed record SoldierKind( string Id, string[] Models, string Hands )
{
	const string Scripts = "character/mp_";

	string[] Words => Id.Split( '_' );
	public string Nation => Words[0];
	public Team Team => Nation == "german" ? Team.Axis : Team.Allies;
	/// <summary>Such as "normandy" or "coat".</summary>
	public string Type => Words.ElementAtOrDefault( 1 );
	/// <summary>His own name, or his number.</summary>
	string Name => string.Join( " ", Words.Skip( 2 ).Select( x => x switch { "macgregor" => "MacGregor", "medicwells" => "Medic Wells", "hooded" => "Hood", "masked" => "Mask", _ => char.ToUpperInvariant( x[0] ) + x[1..] } ) );

	public string Title => Name == "" ? SortTitle : $"{SortTitle} ({Name})";
	/// <summary>Without which of them he is.</summary>
	public string SortTitle => (Nation, Type) switch
	{
		("american", _ ) => "American Ranger",
		(_, "africa" ) => $"{NationTitle( Nation )}, North Africa",
		(_, "normandy" ) => $"{NationTitle( Nation )}, Normandy",
		(_, "winterdark" ) => "German, Dark Winter Coat",
		(_, "winterlight" ) => "German, White Winter Coat",
		(_, "coat" ) => "Russian, Long Coat",
		(_, "padded" ) => "Russian, Padded Jacket",
		_ => $"{NationTitle( Nation )}, {Type}"
	};

	public static string NationTitle( string nation ) => nation switch { "american" => "American", "british" => "British", "russian" => "Russian", _ => "German" };

	/// <summary>The game's colours for the sides.</summary>
	public static Color ColorOf( string nation ) => nation switch { "american" => new( 0.25f, 0.75f, 0.25f ), "british" => new( 0.25f, 0.25f, 0.75f ), "russian" => new( 0.75f, 0.25f, 0.25f ), _ => new( 0.6f, 0.6f, 0.6f ) };

	public string ModelPath => $"mount://{GameMount.Id}/soldiers/{Id}.vmdl";
	public string HandsPath => $"mount://{GameMount.Id}/soldiers/{Hands}.vmdl";
	/// <summary>The arms of those who have none of their own.</summary>
	public static string UsualHands => $"mount://{GameMount.Id}/soldiers/viewmodel_hands_cloth.vmdl";

	public static IEnumerable<SoldierKind> ReadAll( GameMount host )
	{
		foreach ( var file in host.FilesIn( Scripts ).Where( x => x.EndsWith( ".gsc" ) && !x.Contains( "_default" ) ).Order( StringComparer.OrdinalIgnoreCase ).ToArray() )
		{
			var id = file[Scripts.Length..^4].ToLowerInvariant();
			var text = host.ReadText( file );
			text = text[..(text.IndexOf( "precache()" ) is > 0 and var end ? end : text.Length)];
			var parts = new List<string[]>();
			string[] hands = null;
			// Each line has a model, or a list of them of which the game picks any
			foreach ( var line in text.Split( '\n' ) )
			{
				var models = Regex.Match( line, @"xmodelalias\\(\w+)::" ) is { Success: true } listed ? Read( host.ReadText( $"xmodelalias/{listed.Groups[1].Value}.gsc" ) ) : Read( line );
				models = models.Where( x => host.HasFile( $"xmodel/{x}" ) ).ToArray();
				if ( models.Length == 0 ) continue;
				if ( line.Contains( "setViewmodel" ) ) hands = models;
				else parts.Add( models );
			}
			if ( parts.Count == 0 || hands is null ) continue;
			// Those with a name are one man, even if his clothes can differ
			bool named = id.Count( x => x == '_' ) > 1;
			int others = named ? 1 : parts.Max( x => x.Length ), first = named ? id.Sum( x => x ) : 0;
			for ( int i = 0; i < others; i++ ) yield return new( named || others == 1 ? id : $"{id}_{i + 1}", parts.Select( x => x[(first + i) % x.Length] ).ToArray(), hands[0] );
		}
	}

	static string[] Read( string text ) => Regex.Matches( text ?? "", "\"xmodel/([^\"]+)\"" ).Select( x => x.Groups[1].Value.ToLowerInvariant() ).Distinct().ToArray();

	public Assembly Build( GameMount host )
	{
		var whole = new Assembly();
		foreach ( var model in Models ) whole.Add( host, model );
		return host.SoldierRig is { } rig ? whole.SettleFace( rig.Bones ) : whole;
	}
}
