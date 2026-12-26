


namespace IdTech3.jedi;

public static class JediSkin
{
	public static Dictionary<string, string> Parse( string text )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		text = System.Text.RegularExpressions.Regex.Replace( text, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline );
		foreach ( var source in text.Split( '\n' ) )
		{
			var line = source.Split( "//" )[0].Trim();
			int comma = line.IndexOf( ',' );
			if ( comma < 1 )
				continue;
			var surface = line[..comma].Trim().Trim( '"' ).ToLowerInvariant();
			var material = line[(comma + 1)..].Trim().Trim( '"' ).Replace( '\\', '/' ).ToLowerInvariant();
			if ( surface.StartsWith( "tag_" ) || material.Length == 0 )
				continue;
			result[surface] = material;
		}

		return result;
	}
}
