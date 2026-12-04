namespace Diesel;

/// <summary>
/// Mount-wide DDS cache shared by browser, runtime and map materials. Failed loads are cached as null.
/// </summary>
sealed class TextureCache( BundleDatabase database, string mountIdent )
{
	readonly Dictionary<string, Texture> textures = new( StringComparer.Ordinal );
	readonly HashSet<string> normalRA = new( StringComparer.Ordinal );

	/// <summary>The texture at a path, or null when it is missing or invalid (logged once).</summary>
	public Texture Get( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		lock ( textures )
		{
			if ( textures.TryGetValue( path, out var cached ) ) return cached;
		}
		// Upload outside the lock to avoid main-thread deadlocks; races may decode twice.
		Texture texture = null;
		bool isNormalRA = false;
		try
		{
			var bytes = database.Find( "texture", path );
			if ( bytes is null ) Log.Warning( $"{mountIdent}: missing texture {path}" );
			else
			{
				isNormalRA = DdsTexture.IsNormalRA( bytes );
				texture = DieselTextureLoader.LoadDds( bytes );
			}
		}
		catch ( Exception e ) { Log.Warning( $"{mountIdent} texture {path}: {e.Message}" ); }
		lock ( textures )
		{
			if ( textures.TryGetValue( path, out var existing ) ) return existing;
			if ( isNormalRA ) normalRA.Add( path );
			return textures[path] = texture;
		}
	}

	/// <summary>Whether a loaded normal map stores its X channel in alpha.</summary>
	public bool IsNormalRA( string path )
	{
		lock ( textures ) return path is not null && normalRA.Contains( path );
	}

	public void Clear()
	{
		// Not disposed: materials in a live scene may still reference them.
		lock ( textures ) { textures.Clear(); normalRA.Clear(); }
	}
}
