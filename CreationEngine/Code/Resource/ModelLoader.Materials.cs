using CreationEngine.Formats;

namespace CreationEngine;

public sealed partial class ModelLoader
{
	const int CubeFaces = 6;

	static readonly Texture FlatNormal = Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 0 } ).Finish();

	internal static Material CreateMaterial( CreationMount host, NifMaterial surface, string name )
	{
		if ( surface.Refracts )
			return CreateRefraction( host, surface, name );

		// Nothing lit multiplies in a way that the lighting can be part of.
		bool unlit = surface.IsEffect || surface.Blend == NifBlend.Multiply;
		var material = Material.Create( name, unlit ? "shaders/creation/effect.shader" : "shaders/creation/lighting.shader" );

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

		SetAnimation( material, surface );

		material.Set( "g_bFogEnabled", true );
		material.Set( "g_flDecal", surface.IsDecal ? 1f : 0f );
		material.Set( "g_flAlpha", surface.Alpha );
		material.Set( "g_tColor", host.LoadTexture( surface.Color ) ?? Texture.White );

		if ( unlit )
			SetEffect( host, material, surface );
		else
			SetLighting( host, material, surface );
		return material;
	}

	static Material CreateRefraction( CreationMount host, NifMaterial surface, string name )
	{
		var material = Material.Create( name, "shaders/creation/refraction.shader" );
		material.SetFeature( "F_RENDER_BACKFACES", surface.DoubleSided ? 1 : 0 );
		SetAnimation( material, surface );

		material.Set( "g_tNormal", host.LoadTexture( surface.Normal ) ?? FlatNormal );
		material.Set( "g_flAlpha", surface.Alpha );
		material.Set( "g_flRefraction", surface.RefractionStrength );
		return material;
	}

	/// <summary>
	/// The first row of the texture is how each channel plays, and the rest are their samples.
	/// </summary>
	static void SetAnimation( Material material, NifMaterial surface )
	{
		material.SetFeature( "F_ANIMATED", surface.Tracks.Count > 0 ? 1 : 0 );
		if ( surface.Tracks.Count == 0 )
			return;

		int width = Math.Max( Enum.GetValues<NifChannel>().Length, surface.Tracks.Max( x => x.Samples.Length ) );
		int height = 1 + surface.Tracks.Count;
		var texels = new float[width * height * 4];
		void Put( int x, int y, Vector3 value, float w ) => new[] { value.x, value.y, value.z, w }.CopyTo( texels, (y * width + x) * 4 );

		for ( int row = 1; row < height; row++ )
		{
			var track = surface.Tracks[row - 1];
			Put( (int)track.Channel, 0, new Vector3( track.Rate, track.Phase, track.Samples.Length ), track.Reverses ? -row : row );
			for ( int i = 0; i < track.Samples.Length; i++ )
				Put( i, row, track.Samples[i], 1 );
		}

		var data = new byte[texels.Length * sizeof( float )];
		Buffer.BlockCopy( texels, 0, data, 0, data.Length );
		material.Set( "g_tCurves", Texture.Create( width, height, ImageFormat.RGBA32323232F ).WithStaticUsage().WithData( data ).Finish() );

		if ( surface.MovesTexCoords )
			material.Set( "g_vUvTransform", new Vector4( surface.UvOffset.x, surface.UvOffset.y, surface.UvScale.x, surface.UvScale.y ) );
	}

	static bool IsAnimated( NifMaterial surface, NifChannel channel ) => surface.Tracks.Any( x => x.Channel == channel );

	static void SetLighting( CreationMount host, Material material, NifMaterial surface )
	{
		// The shader asks for this itself, but materials made at runtime don't pick that up.
		material.Attributes.Set( "NeedsLightProbe", true );

		bool tangentSpace = (surface.ShaderFlags1 & NifMaterial.Flags1.ModelSpaceNormals) == 0;
		var normal = tangentSpace ? host.LoadTexture( surface.Normal ) : null;
		material.Set( "g_tNormal", normal ?? FlatNormal );

		bool specular = normal is not null && (surface.ShaderFlags1 & NifMaterial.Flags1.Specular) != 0;
		var specularColor = surface.SpecularColor;
		material.Set( "g_vSpecular", new Vector3( specularColor.r, specularColor.g, specularColor.b ) );
		material.Set( "g_flSpecularStrength", Math.Max( surface.SpecularStrength, 0 ) );
		material.Set( "g_flSpecularMap", specular ? 1f : 0f );
		material.Set( "g_flGlossiness", surface.Glossiness );

		// A few name an ordinary texture by mistake.
		var environment = (surface.ShaderFlags1 & NifMaterial.Flags1.EnvironmentMapping) != 0 ? host.LoadTexture( surface.Environment ) : null;
		if ( (surface.EnvironmentScale > 0 || IsAnimated( surface, NifChannel.EnvironmentScale )) && environment is { Depth: CubeFaces } )
		{
			material.Set( "g_tEnvironment", environment );
			// The normal map's specular stands in for a mask that isn't there.
			var mask = host.LoadTexture( surface.EnvironmentMask );
			material.Set( "g_tReflection", mask ?? Texture.White );
			material.Set( "g_flReflectionFromSpecular", mask is null && specular ? 1f : 0f );
			material.Set( "g_flReflectionMap", 1f );
			material.Set( "g_flReflection", surface.EnvironmentScale );
		}

		if ( surface.Tint != NifTint.None )
		{
			material.Set( "g_flTint", (float)surface.Tint );
			material.Set( "g_vTint", new Vector3( surface.TintColor.r, surface.TintColor.g, surface.TintColor.b ) );
			material.Set( "g_tTint", host.LoadTexture( surface.FaceTint ) ?? Texture.White );
		}

		var glow = (surface.ShaderFlags2 & NifMaterial.Flags2.GlowMap) != 0 ? host.LoadTexture( surface.Glow ) : null;
		material.Set( "g_tGlow", glow ?? Texture.White );
		material.Set( "g_flGlowMap", glow is not null ? 1f : 0f );
		if ( glow is not null || (surface.ShaderFlags1 & NifMaterial.Flags1.OwnEmit) != 0 )
		{
			material.Set( "g_vEmission", new Vector3( surface.EmissiveColor.r, surface.EmissiveColor.g, surface.EmissiveColor.b ) );
			material.Set( "g_flBrightness", surface.EmissiveMultiple );
			material.Set( "g_flEmits", 1f );
		}
	}

	static void SetEffect( CreationMount host, Material material, NifMaterial surface )
	{
		material.SetFeature( "F_MULTIPLY", surface.Blend == NifBlend.Multiply ? 1 : 0 );
		if ( !surface.IsEffect )
			return;

		var color = surface.EmissiveColor;
		material.Set( "g_vTint", new Vector3( color.r, color.g, color.b ) );
		material.Set( "g_flBrightness", surface.EmissiveMultiple );

		if ( host.LoadTexture( surface.Greyscale ) is { } palette )
		{
			material.Set( "g_tPalette", palette );
			material.Set( "g_flPaletteColor", (surface.ShaderFlags1 & NifMaterial.Flags1.GreyscaleToColor) != 0 ? 1f : 0f );
			material.Set( "g_flPaletteAlpha", (surface.ShaderFlags1 & NifMaterial.Flags1.GreyscaleToAlpha) != 0 ? 1f : 0f );
		}

		if ( (surface.ShaderFlags1 & NifMaterial.Flags1.UseFalloff) != 0 )
		{
			material.Set( "g_flUseFalloff", 1f );
			material.Set( "g_vFalloff", surface.Falloff );
		}
	}
}
