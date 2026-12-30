using Sandbox;
using System;
using System.Collections.Generic;

namespace BlueCastle;

// Materials are local to the active scene. Equal texture names in different
// maps do not imply that either the image or the finish is the same.
internal sealed class MapMaterialLoader( string prefix, Func<string, MapTextures.Image?> read, int spectator = -1 )
{
	readonly Dictionary<string, Material> materials = new();
	Texture normal;

	internal Material Get( string key )
	{
		if ( materials.TryGetValue( key, out var existing ) ) return existing;
		bool glass = key == "$glass";
		var image = glass || key.Length == 0 ? null : read( key );
		string path = $"{prefix}_material_{materials.Count}";
		bool overlay = image.HasValue && key.EndsWith( "_om" );
		Texture color;
		if ( spectator >= 0 && image.HasValue && SpectatorColors.TryRead( key, spectator, image.Value, out var pixels ) )
		{
			var header = image.Value.Header;
			color = Texture.Create( header.Width, header.Height ).WithData( pixels ).WithStaticUsage().Finish();
		}
		else if ( overlay )
		{
			var header = image.Value.Header;
			color = Texture.Create( header.Width, header.Height ).WithData( BlockColors.Read( image.Value ) ).WithMips().Finish();
		}
		else color = image.HasValue ? Load( path, image.Value ) : Texture.White;
		bool cutout = !glass && (key.Contains( "_alpha" ) || key.Contains( "leaves" ) || key.Contains( "branch" ) ||
			key.Contains( "fern" ) || key.Contains( "grass" ) || key.Contains( "chainlink" ));
		bool unlit = key.EndsWith( "_si" ) || key.StartsWith( "sky_" );
		var material = Material.Create( path, "shaders/standard.shader" );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		normal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 220, 255 } ).Finish();
		material.Set( "g_tNormal", normal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		if ( cutout ) material.SetFeature( "F_ALPHA_TEST", 1 );
		if ( unlit ) material.SetFeature( "F_UNLIT", 1 );
		if ( overlay )
		{
			bool glow = key.StartsWith( "additive_" ) || key.StartsWith( "backlit_" );
			material.SetFeature( glow ? "F_TRANSLUCENT" : "F_ALPHA_TEST", 1 );
			if ( glow ) material.SetFeature( "F_UNLIT", 1 );
			material.Set( "g_vColorTint", glow ? new Vector3( 1, 0.74f, 0.42f ) : Vector3.One * 0.48f );
		}
		if ( glass )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_flOpacityScale", 0.24f );
			material.Set( "g_vColorTint", new Vector3( 0.46f, 0.66f, 0.76f ) );
		}
		if ( !image.HasValue && !glass ) material.Set( "g_vColorTint", new Vector3( 0.41f, 0.4f, 0.39f ) );
		material.Set( "g_tColor", color );
		return materials[key] = material;
	}

	static Texture Load( string path, MapTextures.Image image )
	{
		var header = image.Header;
		return Texture.Create( header.Width, header.Height, header.Dxt5 ? ImageFormat.DXT5 : ImageFormat.DXT1 )
			.WithName( path )
			.WithMipSource( header.Levels.Length, request =>
			{
				foreach ( var mip in request )
				{
					var level = header.Levels[mip.Level];
					image.Data.AsSpan( level.Offset, level.Length ).CopyTo( mip.Data );
				}
			} )
			.WithStaticUsage()
			.Finish();
	}
}
