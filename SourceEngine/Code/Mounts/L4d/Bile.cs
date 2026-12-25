using System;

namespace Source1.Valve;

public sealed partial class Left4Dead
{
	internal override Texture CreateSpecialTexture( SourceTexture source, string path, string name ) => CreateBile( this, source, path, name );

	/// <summary>
	/// The Boomer's screen splash is a distortion map, not a picture: engine_post colors what its alpha covers between its
	/// $vomitColor1 and $vomitColor2. Drawn as is, it's a rainbow.
	/// </summary>
	internal static Texture CreateBile( SourceGameMount mount, SourceTexture source, string path, string name )
	{
		if ( !path.EndsWith( "particle/vomitscreensplash.vtf", StringComparison.OrdinalIgnoreCase )
			|| source.Header.HiResFormat != VtfFormat.BGRA8888
			|| mount.GetContentPath( "materials/dev/engine_post.vmt", "" ) is null ) return null;

		var post = new VmtParameters( VmtFile.SelectParameters( mount.GetSourceMaterial( "dev/engine_post" ).Source ), name );
		var first = post.Vector( "$vomitcolor1", Vector3.One );
		var second = post.Vector( "$vomitcolor2", first );
		// shortcut: engine_post blends the summed splashes over the scene once; a dozen drawn one by one hide it, so each is thinned.
		const float opacity = 0.3f;
		var pixels = source.ReadFrame( 0 ).GetHiResPixelData( 0 );
		var colors = new Color32[pixels.Length / 4];
		for ( var i = 0; i < colors.Length; i++ )
		{
			var color = Vector3.Lerp( first, second, pixels[i * 4 + 2] / 255f );
			colors[i] = new Color( color.x, color.y, color.z, pixels[i * 4 + 3] / 255f * opacity ).ToColor32();
		}
		return Texture.Create( source.Header.Width, source.Header.Height ).WithName( name ).WithData<Color32>( colors ).WithMips().Finish();
	}
}
