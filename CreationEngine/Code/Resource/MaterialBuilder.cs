using CreationEngine.Formats;
using Sandbox.Utility;

namespace CreationEngine;

/// <summary>
/// What materials have in common, for shaders to go along with.
/// </summary>
static class MaterialBuilder
{
	/// <summary>Set how a surface blends with what's behind it.</summary>
	public static void SetBlend( MaterialDescription material, SurfaceMaterial surface )
	{
		bool translucent = surface.Blend != NifBlend.Opaque;
		material.SetFeature( "F_RENDER_BACKFACES", surface.DoubleSided ? 1 : 0 );
		material.SetFeature( "F_TRANSLUCENT", translucent ? 1 : 0 );
		material.SetFeature( "F_ADDITIVE_BLEND", surface.Blend == NifBlend.Additive ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", surface.AlphaTest && !translucent ? 1 : 0 );

		// Anything that blends as well as testing still drops the pixels that fail.
		if ( surface.AlphaTest && translucent )
			material.Set( "g_flAlphaClip", surface.AlphaThreshold );
		else if ( surface.AlphaTest )
			material.Set( "g_flAlphaTestReference", Math.Clamp( surface.AlphaThreshold, 0.01f, 0.99f ) );

		// Nothing else has any use for it.
		if ( surface.AlphaTest || translucent )
			material.Set( "g_flAlpha", surface.Alpha );
	}

	/// <summary>
	/// The first row of the texture is how each channel plays, and the rest are their samples.
	/// </summary>
	public static void SetAnimation( MaterialDescription material, SurfaceMaterial surface )
	{
		material.SetFeature( "F_ANIMATED", surface.Tracks.Count > 0 ? 1 : 0 );
		if ( surface.Tracks.Count == 0 )
			return;

		var tracks = surface.Tracks.OrderBy( x => x.Channel ).ToArray();
		int width = Math.Max( Enum.GetValues<NifChannel>().Length, tracks.Max( x => x.Samples.Length ) );
		int height = 1 + tracks.Length;
		var texels = new float[width * height * 4];
		void Put( int x, int y, Vector3 value, float w ) => new[] { value.x, value.y, value.z, w }.CopyTo( texels, (y * width + x) * 4 );

		for ( int row = 1; row < height; row++ )
		{
			var track = tracks[row - 1];
			Put( (int)track.Channel, 0, new Vector3( track.Rate, track.Phase, track.Samples.Length ), track.Reverses ? -row : row );
			for ( int i = 0; i < track.Samples.Length; i++ )
				Put( i, row, track.Samples[i], 1 );
		}

		var data = new byte[texels.Length * sizeof( float )];
		Buffer.BlockCopy( texels, 0, data, 0, data.Length );
		material.Set( "g_tCurves", new MaterialTexture( $"curves {width}x{height} {Crc64.FromBytes( data ):x16}",
			() => Texture.Create( width, height, ImageFormat.RGBA32323232F ).WithStaticUsage().WithData( data ).Finish() ) );

		if ( surface.MovesTexCoords )
			material.Set( "g_vUvTransform", new Vector4( surface.UvOffset.x, surface.UvOffset.y, surface.UvScale.x, surface.UvScale.y ) );
	}
}
