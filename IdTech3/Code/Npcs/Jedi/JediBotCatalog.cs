using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IdTech3.jedi;

public sealed record JediBotProfile( string Id, string Name, string Model, string Personality, float Reflex, float Accuracy, bool PerfectAim, IReadOnlyDictionary<string, float> WeaponWeights )
{
	public float TurnSpeed { get; init; } = .01f;
	public float CombatTurnSpeed { get; init; } = .01f;
	public float MaxTurn { get; init; } = 180;
	public string ModelMount { get; init; } = "jediacademy";
	public string ModelPath => $"mount://{ModelMount}/{CharacterSource( Model )}.vmdl";
	internal static string CharacterSource( string model ) =>
		$"models/players/{model}/{(model == "mouse" ? "lower.md3" : "model.glm")}";
	public float ReactionMilliseconds( int skill ) => Math.Clamp( Reflex / Math.Clamp( skill, 1, 5 ), 0, 2000 );
	public float AimErrorDegrees( int skill ) => PerfectAim ? 0 : Accuracy / Math.Clamp( skill, 1, 5 );
}

/// <summary>Reads the installed multiplayer bot roster and personality files, without copying game assets.</summary>
public static class JediBotCatalog
{
	public static JediBotProfile[] Load( JediAcademyMount mount )
	{
		var data = mount?.ReadFile( "botfiles/bots.txt" );
		if ( data == null )
			return [];
		var profiles = new List<JediBotProfile>();
		foreach ( var record in ParseRoster( Encoding.UTF8.GetString( data ) ) )
		{
			string name = record.GetValueOrDefault( "name" );
			string model = record.GetValueOrDefault( "model" )?.ToLowerInvariant();
			string personality = JediAcademyMount.Normalize( record.GetValueOrDefault( "personality" )?.TrimStart( '/' ) );
			if ( string.IsNullOrWhiteSpace( name ) || model == null || !Regex.IsMatch( model, "^[a-z0-9_]+$" ) || personality == null || !personality.StartsWith( "botfiles/" ) )
				continue;
			var bytes = mount.ReadFile( personality );
			if ( bytes == null || mount.GetByPath( $"mount://jediacademy/models/players/{model}/model.glm.vmdl" ) == null )
				continue;
			profiles.Add( ParsePersonality( model + "_" + Regex.Replace( name.ToLowerInvariant(), "[^a-z0-9]+", "_" ).Trim( '_' ), name, model, personality, Encoding.UTF8.GetString( bytes ) ) );
		}
		return profiles.DistinctBy( p => p.Id ).OrderBy( p => p.Name, StringComparer.OrdinalIgnoreCase ).ToArray();
	}

	public static Dictionary<string, string>[] ParseRoster( string text )
	{
		if ( text == null || text.Length > 1024 * 1024 )
			throw new InvalidDataException( "Invalid bot roster" );
		text = Regex.Replace( text, @"/\*[\s\S]*?\*/|//[^\r\n]*", "" );
		return Regex.Matches( text, @"\{([^{}]*)\}" ).Select( block =>
		{
			var values = Regex.Matches( block.Groups[1].Value, "\"([^\"]*)\"|([^\\s]+)" ).Select( m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value ).ToArray();
			var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			for ( int i = 0; i + 1 < values.Length; i += 2 )
				result[values[i]] = values[i + 1];
			return result;
		} ).ToArray();
	}

	public static JediBotProfile ParsePersonality( string id, string name, string model, string path, string text )
	{
		// Chat sections contain free text, not EFX-style key/value data.
		int chat = text.IndexOf( "BEGIN_CHAT_GROUPS", StringComparison.OrdinalIgnoreCase );
		var blocks = JediEffectScript.Parse( chat < 0 ? text : text[..chat], path ).Primitives;
		var info = blocks.FirstOrDefault( b => b.Kind == "generalbotinfo" );
		float Number( string key, float fallback ) => float.TryParse( info?.Get( key ).FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) && float.IsFinite( value ) ? value : fallback;
		var weights = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
		foreach ( var item in blocks.FirstOrDefault( b => b.Kind == "botweaponweights" )?.Values ?? [] )
			if ( float.TryParse( item.Value.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) && float.IsFinite( value ) )
				weights[item.Key] = value;
		return new( id, name, model, path, Math.Max( Number( "reflex", 1000 ), 0 ), Math.Max( Number( "accuracy", 40 ), 0 ), Number( "perfectaim", 0 ) != 0, weights )
		{
			TurnSpeed = Math.Clamp( Number( "turnspeed", .01f ), .001f, 1 ),
			CombatTurnSpeed = Math.Clamp( Number( "turnspeed_combat", .01f ), .001f, 1 ),
			MaxTurn = Math.Clamp( Number( "maxturn", 180 ), 1, 720 )
		};
	}
}
