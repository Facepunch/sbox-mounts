using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace REEngine;

internal static class ItemMaterials
{
	internal readonly record struct Surface( string Color, string Mask, string Shader, bool Glass );

	internal static Dictionary<string, string> Read( AssetData data )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (name, surface) in ReadSurfaces( data, true ) )
			if ( surface.Color is not null ) result[name] = surface.Color;
		return result;
	}

	// MDF2 version 40 stores two string pointers in each texture binding,
	// one for the shader input and one for the path relative to natives/stm.
	internal static Dictionary<string, Surface> ReadSurfaces( AssetData data, bool itemsOnly = false )
	{
		var result = new Dictionary<string, Surface>( StringComparer.OrdinalIgnoreCase );
		if ( data.I32( 0 ) != 0x46444d || data.U16( 4 ) != 1 )
			throw new InvalidDataException( "Unsupported MDF header" );

		int count = data.U16( 6 );
		const int stride = 100;
		data.Range( 16, count * stride );
		for ( int i = 0; i < count; i++ )
		{
			int material = 16 + i * stride;
			string name = data.Name( material, true );
			if ( itemsOnly && !name.EndsWith( "_Default", StringComparison.OrdinalIgnoreCase ) ) continue;

			int textures = data.I32( material + 20 );
			if ( textures is < 1 or > 128 ) continue;
			string shader = itemsOnly ? "" : Path.GetFileNameWithoutExtension( Name( data, material + 84 ) );
			bool glass = (name.Contains( "glass", StringComparison.OrdinalIgnoreCase ) &&
				!name.Contains( "GlassBlack" ) && !name.Contains( "GlassBrick" )) ||
				shader is "env_crystal" or "env_mirror" or "m_glassreflectivetransparent_master";
			string color = null;
			string mask = null;
			bool reflection = false;
			int table = data.Address( material + 60, textures * 32 );
			for ( int j = 0; j < textures; j++ )
			{
				int binding = table + j * 32;
				string key = data.Name( binding, true );
				if ( key == "FakeGlassMap" ) reflection = true;
				bool primary = key is "BaseDielectricMap" or "BaseMap";
				if ( !primary && (itemsOnly || key is not ("BaseMetalMap" or "BaseMapAlpha" or "L1_BaseDielectricMap" or
					"Layer0_ALBD" or "LED_ALB" or "NormalRoughnessAlphaMap")) ) continue;
				var path = Name( data, binding + 16 );
				if ( !path.EndsWith( ".tex" ) ) continue;
				path = path[..^4];
				if ( path.Length is < 1 or > 180 || path.StartsWith( '/' ) ||
					!path.All( c => char.IsAsciiLetterOrDigit( c ) || c is '/' or '_' or '-' || (!itemsOnly && c == ' ') ) ) continue;

				if ( key == "NormalRoughnessAlphaMap" ) mask = path;
				else if ( primary || color is null ) color = path;
			}

			// The blue channel in NRRA is coverage. NRRO stores occlusion
			// instead. Some decals already include alpha in their colour map.
			if ( mask?.EndsWith( "_alp" ) == true ) mask = mask[..^4] + "_nrra";
			if ( mask?.EndsWith( "_nrra" ) != true || color?.EndsWith( "_alba" ) == true ) mask = null;
			// Vehicle windows use a reflection layer over a white base.
			if ( reflection && shader == "env_transparent" && color?.EndsWith( "/nullwhite" ) == true )
				glass = true;
			result[name] = new( color, mask, shader, glass );
		}
		return result;
	}

	static string Name( AssetData data, int offset ) => data.Name( offset, true ).Replace( '\\', '/' ).ToLowerInvariant();
}
