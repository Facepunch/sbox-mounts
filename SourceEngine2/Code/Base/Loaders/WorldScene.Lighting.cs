using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2.Base;

sealed partial class WorldScene
{
	// Like the generated models, these textures must survive the scene file round trip.
	readonly Dictionary<string, Texture> lightingTextures = new();
	bool shadowMask;

	void LoadLighting( Scene scene, WorldFile world )
	{
		string Find( string name ) => world.Lightmaps.FirstOrDefault( path => System.IO.Path.GetFileNameWithoutExtension( path ) == name );
		Texture Load( string file ) => local.FindDependency( file, ResourceType.Texture ) is { } path ? Texture.Load( path, false ) : null;

		// The mount's shaders decode either directional or spherical harmonic lightmaps.
		var irradiance = Find( "irradiance" );
		var direction = Find( "directional_irradiance" );
		if ( irradiance is null || direction is null )
		{
			irradiance = Find( "directional_irradiance_sh2_dc" );
			direction = Find( "directional_irradiance_sh2_lum" );
		}
		if ( irradiance is null || direction is null ) return;

		Texture indices, strengths;
		if ( Find( "direct_light_shadows" ) is { } mask )
		{
			indices = ShadowTexture( "surface_indices.vtex" );
			strengths = ShadowTexture( mask );
			shadowMask = true;
		}
		else
		{
			indices = Load( Find( "direct_light_indices" ) );
			strengths = Load( Find( "direct_light_strengths" ) );
		}

		if ( indices is not { IsError: false } || strengths is not { IsError: false } ) return;
		if ( Load( irradiance ) is not { IsError: false } indirect || Load( direction ) is not { IsError: false } directional ) return;

		scene.LightingMode = SceneLightingMode.Lightmap;
		scene.Lightmap.Textures = new LightmapTextures( indices, strengths, indirect, directional )
		{
			UvScale = world.LightmapUvScale
		};
	}

	Texture ShadowTexture( string source )
	{
		if ( lightingTextures.TryGetValue( source, out var existing ) ) return existing;
		var name = $"{ResourcePrefix}/lighting/{source}";
		return lightingTextures[source] = source switch
		{
			"surface_indices.vtex" => Texture.CreateArray( 1, 1, 1 ).WithName( name ).WithData( [0, 255, 255, 255] ).Finish(),
			"probe_indices.vtex" => Texture.CreateVolume( 1, 1, 1 ).WithName( name ).WithData( [0, 255, 255, 255] ).Finish(),
			_ => ConvertMask( source, name )
		};
	}

	// Channel masks store occlusion. A scene bake stores the square root of the amount
	// of light reaching each texel, and a second texture assigning channels to lights.
	Texture ConvertMask( string source, string name )
	{
		if ( local.ReadDependency( source ) is not { } bytes ) return null;
		var mask = CompiledTexture.Read( bytes );
		var format = mask.Format;
		if ( format is not (ImageFormat.ATI1N or ImageFormat.ATI2N or ImageFormat.BC7) || mask.Width % 4 != 0 || mask.Height % 4 != 0 ) return null;

		// The sun uses channel zero. Other lights are rendered in realtime. Decode
		// in strips to avoid a GPU readback and a full RGBA copy of an 8K atlas.
		int count = checked(mask.Width * mask.Height * mask.Depth);
		var strengths = new byte[count];
		int strip = mask.Width * Math.Min( mask.Height, 256 );
		var pixels = new byte[strip * 4];
		Span<byte> visibility = stackalloc byte[256];
		for ( int i = 0; i < visibility.Length; i++ )
			visibility[i] = (byte)MathF.Round( 255 * MathF.Sqrt( 1 - i / 255f ) );

		for ( int start = 0; start < count; start += strip )
		{
			int length = Math.Min( strip, count - start );
			mask.ReadRows( start / mask.Width, length / mask.Width, pixels );
			for ( int i = 0; i < length; i++ ) strengths[start + i] = visibility[pixels[i * 4 + 2]];
		}

		return mask.Depth > 1
			? Texture.CreateVolume( mask.Width, mask.Height, mask.Depth, ImageFormat.I8 ).WithName( name ).WithData( strengths ).Finish()
			: Texture.CreateArray( mask.Width, mask.Height, 1, ImageFormat.I8 ).WithName( name ).WithData( strengths ).Finish();
	}

	// Keep decoded arrays only while reading the entity lump. Each environment probe
	// uses a single cubemap, with six faces in each mip.
	sealed class ProbeLighting( WorldScene scene )
	{
		static readonly uint CubemapTexture = new StringToken( "cubemaptexture" ).Value;
		static readonly uint ShadowMask = new StringToken( "lightprobetexture_dlshd" ).Value;
		readonly Dictionary<string, (CompiledTexture Texture, byte[] Buffer)> cubemaps = new();

		public void Resolve( MapLoader.ObjectEntry entity, Dictionary<uint, string> values )
		{
			if ( !values.ContainsKey( CubemapTexture ) && !values.ContainsKey( ShadowMask ) ) return;
			if ( entity.GetValue<bool>( "startdisabled" ) ) return;

			int index = entity.GetValue( "array_index", -1 );
			if ( index >= 0 && entity.GetString( "cubemaptexture" ) is string cube )
			{
				cube = cube.Replace( '\\', '/' );
				var key = $"cubemaps/{index}/{cube}";
				if ( !scene.lightingTextures.ContainsKey( key ) )
					scene.lightingTextures[key] = LoadCubemap( cube, index, $"{scene.ResourcePrefix}/lighting/{key}" );
				values[CubemapTexture] = scene.lightingTextures[key]?.ResourcePath;
			}
			if ( scene.shadowMask && entity.GetString( "lightprobetexture_dlshd" ) is string mask )
			{
				values[new StringToken( "lightprobetexture_dli" ).Value] = scene.ShadowTexture( "probe_indices.vtex" ).ResourcePath;
				values[new StringToken( "lightprobetexture_dls" ).Value] = scene.ShadowTexture( mask.Replace( '\\', '/' ) )?.ResourcePath;
			}
		}

		Texture LoadCubemap( string source, int index, string name )
		{
			if ( !cubemaps.TryGetValue( source, out var array ) )
			{
				if ( scene.local.ReadDependency( source ) is not { } bytes ) return null;
				var texture = CompiledTexture.Read( bytes );
				if ( texture.CubemapCount == 0 || texture.Format is null ) return null;
				cubemaps[source] = array = (texture, new byte[checked((int)(texture.DataSize / texture.CubemapCount))]);
			}
			var (file, pixels) = array;
			if ( (uint)index >= file.CubemapCount ) return null;
			int offset = 0;
			for ( int mip = file.Mips - 1; mip >= 0; --mip )
			{
				var data = file.Mip( mip );
				int size = data.Length / file.CubemapCount;
				data.Slice( index * size, size ).CopyTo( pixels.AsSpan( offset ) );
				offset += size;
			}
			return Texture.CreateCube( file.Width, file.Height, file.Format.Value )
				.WithName( name ).WithMips( file.Mips ).WithStaticUsage().WithData( pixels ).Finish();
		}
	}
}
