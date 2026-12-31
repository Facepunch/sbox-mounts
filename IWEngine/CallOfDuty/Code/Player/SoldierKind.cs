using System.Text.RegularExpressions;

namespace CallOfDuty;

/// <summary>Whom a soldier fights for.</summary>
public enum Team { None, Allies, Axis }

/// <summary>One of the game's soldiers, put together the way its scripts do.</summary>
/// <param name="Id">The game's name for him, such as "american_airborne01_winter".</param>
/// <param name="Models">His body, head, helmet and gear.</param>
/// <param name="Hands">The arms he sees himself with.</param>
sealed record SoldierKind( string Id, string[] Models, string Hands )
{
	const string Scripts = "character/mp_";

	public string Nation => Id[..Id.IndexOf( '_' )];
	public Team Team => Nation == "german" ? Team.Axis : Team.Allies;
	public bool IsWinter => Id.EndsWith( "_winter" );
	/// <summary>Such as "airborne".</summary>
	public string Type => Regex.Match( Id, @"^[a-z]+_([a-z]+)" ).Groups[1].Value;
	int Number => int.TryParse( Regex.Match( Id, @"\d+" ).Value, out int number ) ? number : 1;

	public string Title => $"{SortTitle} {Number}";
	/// <summary>Without which of them he is.</summary>
	public string SortTitle => $"{NationTitle( Nation )} {Type switch
	{
		"airborne" => "Airborne",
		"commando" => "Commando",
		"conscript" => "Conscript",
		"veteran" => "Veteran",
		"waffen" => "Waffen",
		"wehrmacht" => "Wehrmacht",
		"kriegsmarine" => "Kriegsmarine",
		"fallschirmjagercamo" => "Fallschirmjäger, Camouflage",
		"fallschirmjagergrey" => "Fallschirmjäger, Grey",
		_ => Type
	}}{(IsWinter ? ", Winter" : "")}";

	public static string NationTitle( string nation ) => nation switch { "american" => "American", "british" => "British", "russian" => "Russian", _ => "German" };

	/// <summary>The game's colours for the sides.</summary>
	public static Color ColorOf( string nation ) => nation switch { "american" => new( 0.25f, 0.75f, 0.25f ), "british" => new( 0.25f, 0.25f, 0.75f ), "russian" => new( 0.75f, 0.25f, 0.25f ), _ => new( 0.6f, 0.6f, 0.6f ) };

	public string ModelPath => $"mount://{GameMount.Id}/soldiers/{Id}.vmdl";
	public string HandsPath => $"mount://{GameMount.Id}/soldiers/{Hands}.vmdl";
	/// <summary>The arms of those who have none of their own.</summary>
	public static string UsualHands => $"mount://{GameMount.Id}/soldiers/viewmodel_hands_us.vmdl";

	public static IEnumerable<SoldierKind> ReadAll( GameMount host )
	{
		foreach ( var file in host.FilesIn( Scripts ).Where( x => x.EndsWith( ".gsc" ) && !x.Contains( "_clean" ) && !x.Contains( "_default" ) ).Order( StringComparer.OrdinalIgnoreCase ).ToArray() )
		{
			var id = file[Scripts.Length..^4].ToLowerInvariant();
			var text = host.ReadText( file );
			text = text[..(text.IndexOf( "precache()" ) is > 0 and var end ? end : text.Length)];
			int number = int.TryParse( Regex.Match( id, @"\d+" ).Value, out int own ) ? own : 1;
			var models = new List<string>();
			string hands = null;
			// Each line has a model, or a list of them of which the game picks any
			foreach ( var line in text.Split( '\n' ) )
			{
				var model = Regex.Match( line, "\"xmodel/([^\"]+)\"" ) is { Success: true } named ? named.Groups[1].Value : Regex.Match( line, @"xmodelalias\\(\w+)::" ) is { Success: true } listed ? Pick( host, listed.Groups[1].Value, number ) : null;
				if ( model is null ) continue;
				if ( line.Contains( "setViewmodel" ) ) hands = model.ToLowerInvariant();
				else models.Add( model );
			}
			if ( models.Count > 0 && hands is not null ) yield return new( id, models.ToArray(), hands );
		}
	}

	static string Pick( GameMount host, string list, int number )
	{
		var all = Regex.Matches( host.ReadText( $"xmodelalias/{list}.gsc" ) ?? "", "\"xmodel/([^\"]+)\"" ).Select( x => x.Groups[1].Value ).Distinct().ToArray();
		return all.Length == 0 ? null : all[(number * 7 - 7) % all.Length];
	}

	public Assembly Build( GameMount host )
	{
		var whole = new Assembly();
		foreach ( var model in Models ) whole.Add( host, model );
		return whole;
	}
}
