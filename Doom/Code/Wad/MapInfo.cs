using System;
using System.Text;

namespace Doom.Wad;

internal abstract record MapEnding
{
	private MapEnding() { }
	internal sealed record Game : MapEnding;
	internal sealed record Cast : MapEnding;
	internal sealed record Bunny : MapEnding;
	internal sealed record Picture( string Name ) : MapEnding;
}

internal sealed class MapInfo
{
	public string Title, Next, NextSecret, Sky, Music;
	public MapEnding Ending;
	public string InterText, InterTextSecret, InterBackdrop, InterMusic;
	public List<(string Actor, int Special, int Tag)> BossActions;

	internal static (Dictionary<string, MapInfo> Maps, List<string> Episodes) Read( IReadOnlyList<WadFile> layers )
	{
		var maps = new Dictionary<string, MapInfo>( StringComparer.OrdinalIgnoreCase );
		var episodes = new List<string>();
		foreach ( var wad in layers.Reverse() )
		{
			if ( wad.FindLump( "UMAPINFO" ) is not { } lump ) continue;
			var tokens = new Tokens( Encoding.UTF8.GetString( lump.ReadAllBytes() ) );
			while ( tokens.Next() is { } token )
			{
				if ( !token.Equals( "map", StringComparison.OrdinalIgnoreCase ) || tokens.Next() is not { } name || tokens.Next() != "{" ) continue;
				if ( !maps.TryGetValue( name, out var info ) ) maps[name] = info = new();
				while ( tokens.Next() is { } key && key != "}" )
				{
					if ( tokens.Next() != "=" || tokens.Next() is not { } value ) break;
					var field = key.ToLowerInvariant();
					switch ( field )
					{
						case "bossaction":
							info.BossActions ??= [];
							if ( value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ) info.BossActions.Clear();
							else if ( tokens.TryComma() && int.TryParse( tokens.Next(), out int special )
								&& tokens.TryComma() && int.TryParse( tokens.Next(), out int tag ) )
								info.BossActions.Add( (value, special, tag) );
							break;
						case "episode":
							if ( value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ) episodes.Clear();
							else episodes.Add( name.ToUpperInvariant() );
							break;
						case "skytexture": info.Sky = value.ToUpperInvariant(); break;
						case "music": info.Music = value.ToUpperInvariant(); break;
						case "levelname": info.Title = value; break;
						case "next": info.Next = value.ToUpperInvariant(); break;
						case "nextsecret": info.NextSecret = value.ToUpperInvariant(); break;
						case "endgame" or "endcast" or "endbunny":
							info.Ending = value.Equals( "true", StringComparison.OrdinalIgnoreCase ) ? field switch
							{
								"endcast" => new MapEnding.Cast(), "endbunny" => new MapEnding.Bunny(), _ => new MapEnding.Game()
							} : null;
							break;
						case "intertext" or "intertextsecret":
							{
								var lines = new StringBuilder( value );
								while ( tokens.TryComma() ) lines.Append( '\n' ).Append( tokens.Next() );
								var story = value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ? "" : lines.ToString();
								if ( key.Equals( "intertext", StringComparison.OrdinalIgnoreCase ) ) info.InterText = story;
								else info.InterTextSecret = story;
							}
							break;
						case "interbackdrop": info.InterBackdrop = value.ToUpperInvariant(); break;
						case "intermusic": info.InterMusic = value.ToUpperInvariant(); break;
						case "endpic":
							info.Ending = value.Equals( "clear", StringComparison.OrdinalIgnoreCase ) ? null : new MapEnding.Picture( value.ToUpperInvariant() );
							break;
					}
					while ( tokens.TryComma() ) tokens.Next();
				}
			}
		}
		return (maps, episodes);
	}

}
