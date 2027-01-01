using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Prey.Formats;

/// <summary>Someone who's aboard the station, as the game describes them.</summary>
/// <param name="Name">What they're called.</param>
/// <param name="Group">What they do there: "Security", "Engineers", "Scientists".</param>
/// <param name="Character">The file that says what they look like, without its folder.</param>
/// <param name="Voice">Whose recordings they speak with.</param>
internal sealed record CrewMember( string Name, string Group, string Character, ulong Voice, float Health, bool Armed )
{
	const string Prototypes = "Libs/EntityArchetypes/ArkHumans.xml", Characters = "Ark/Campaign/CharacterLibrary.xml";

	/// <summary>Everyone there is, once for each way that someone looks.</summary>
	public static CrewMember[] ReadAll( Func<string, byte[]> read )
	{
		var known = new Dictionary<string, (string Name, ulong Voice)>();
		void Learn( CryXml node )
		{
			if ( node["ID"] is { } id && node["Voice"] is { } voice )
				known[id] = (node["Name"], Number( voice ));
			foreach ( var child in node.Children )
				Learn( child );
		}
		if ( read( Characters ) is { } library )
			Learn( CryXml.Read( library ) );

		var crew = new List<CrewMember>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var prototype in CryXml.Read( read( Prototypes ) ).Children.Where( x => x["Class"] == "ArkHuman" ) )
		{
			if ( Find( prototype, "fileModel" ) is not { } model || !model.Contains( "/humansfinal/", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var file = model.Substring( model.LastIndexOf( '/' ) + 1 ).Split( '.' )[0];
			if ( !seen.Add( file ) )
				continue;
			var title = (prototype["Name"] ?? file).Split( '.' );
			var (name, voice) = known.GetValueOrDefault( Find( prototype, "character_Character" ) ?? "" );
			ulong own = Number( Find( prototype, "voice_VoiceOverride" ) );
			crew.Add( new CrewMember( string.IsNullOrWhiteSpace( name ) ? title[^1].Trim() : name.Trim(), title[0], file, own != 0 ? own : voice,
				float.TryParse( Find( prototype, "fHealth" ), NumberStyles.Float, CultureInfo.InvariantCulture, out float health ) ? health : 300, Find( prototype, "bIsArmed" ) == "1" ) );
		}
		return crew.ToArray();
	}

	static ulong Number( string text ) => ulong.TryParse( text, out ulong number ) ? number : 0;

	/// <summary>One of its properties, whichever group of those it's in.</summary>
	static string Find( CryXml node, string property )
	{
		if ( node[property] is { } own )
			return own;
		foreach ( var child in node.Children )
		{
			if ( Find( child, property ) is { } found )
				return found;
		}
		return null;
	}
}
