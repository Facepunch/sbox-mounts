namespace IWEngine;

/// <summary>Pictures of a game for the screen, read when they are first needed.</summary>
sealed class HudPictures( IWMount game )
{
	readonly Dictionary<string, Texture> _known = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>They have to be read again when the game was mounted anew.</summary>
	public void Forget() => _known.Clear();

	/// <summary>A picture by its name, or null when the installation doesn't have it. One that begins with a dash is mirrored, which some menus do.</summary>
	public Texture Load( string name )
	{
		if ( string.IsNullOrEmpty( name ) || Application.IsDedicatedServer || game is not { IsMounted: true, IsIndexed: true } ) return null;
		if ( _known.TryGetValue( name, out var known ) && (known is null || known.IsValid()) ) return known;
		var own = $"{game.Ident}_hud_{name}";
		return _known[name] = name[0] == '-' ? Mirror( name[1..], own ) : game.LoadPicture( name, own );
	}

	Texture Mirror( string name, string own )
	{
		if ( game.ReadPicture( name ) is not { } read ) return null;
		var (from, wide, high) = (TextureDecoder.ToRgba( read ), read.Width, read.Height);
		var data = new byte[wide * high * 4];
		for ( int y = 0; y < high; y++ )
			for ( int x = 0; x < wide; x++ ) Array.Copy( from, (y * wide + x) * 4, data, (y * wide + wide - 1 - x) * 4, 4 );
		return Texture.Create( wide, high ).WithName( own ).WithData<byte>( data ).Finish();
	}
}
