using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>Pictures of the game for the screen, read when they are first needed.</summary>
static class HudPicture
{
	static readonly Dictionary<string, Texture> _known = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>They have to be read again when the game was mounted anew.</summary>
	public static void Forget() => _known.Clear();

	/// <summary>The other way around, which the game's menus do with some.</summary>
	static Texture Mirror( GameMount mount, string name )
	{
		if ( mount.ReadPicture( name ) is not { } read ) return null;
		var (from, wide, high) = (TextureDecoder.ToRgba( read ), read.Width, read.Height);
		var data = new byte[wide * high * 4];
		for ( int y = 0; y < high; y++ )
			for ( int x = 0; x < wide; x++ ) Array.Copy( from, (y * wide + x) * 4, data, (y * wide + wide - 1 - x) * 4, 4 );
		return Texture.Create( wide, high ).WithName( $"mw2_hud_-{name}" ).WithData<byte>( data ).Finish();
	}

	/// <summary>A picture by its name, or null when the installation doesn't have it. One that begins with a dash is mirrored.</summary>
	public static Texture Load( string name )
	{
		if ( string.IsNullOrEmpty( name ) || Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( GameMount.Id ) is not GameMount { IsMounted: true, IsIndexed: true } mount ) return null;
		if ( _known.TryGetValue( name, out var known ) && (known is null || known.IsValid()) ) return known;
		if ( name[0] == '-' ) return _known[name] = Mirror( mount, name[1..] );
		return _known[name] = mount.FindMaterial( name ) is not { } material ? null : mount.Materials.LoadImage( material, $"mw2_hud_{name}" );
	}
}
