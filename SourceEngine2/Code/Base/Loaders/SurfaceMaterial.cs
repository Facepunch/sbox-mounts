using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2.Base;

// Games without a compiled surface library still reference common material hashes in VPHYS.
static class SurfaceMaterial
{
	static readonly Dictionary<uint, string> Aliases = new();

	static SurfaceMaterial()
	{
		Add( "metal", "solidmetal", "metalbox", "metalgrate", "metalvent", "metalvehicle", "metalbarrel", "grate", "chainlink" );
		Add( "metal.sheet", "sheetmetal", "metalpanel", "metal_sheet" );
		Add( "wood", "woodcrate", "woodbox", "wood_plank", "wood_solid" );
		Add( "wood.sheet", "woodpanel", "wood_panel" );
		Add( "ceramic", "tile", "pottery", "porcelain" );
		Add( "dirt", "mud", "sand", "gravel", "soil", "snow" );
		Add( "fabric", "cloth", "carpet", "leather" );
		Add( "glass", "glassbottle", "glassfloor" );
		Add( "flesh", "playerflesh", "bloodyflesh", "alienflesh", "armorflesh" );
		Add( "water", "wade", "slime", "puddle" );
		Add( "plastic", "plasticbox", "plastic_barrel" );
		Add( "default", "concrete", "brick", "rock", "plaster", "asphalt" );

		static void Add( string material, params string[] names )
		{
			foreach ( var name in names ) Aliases[new StringToken( name ).Value] = material;
		}
	}

	public static Surface FindFallback( uint hash ) => Aliases.TryGetValue( hash, out var name ) ? Surface.FindByName( name ) : null;

	// Valve prefixes surfaces with their usage (world, prop, base) and suffixes with a variant.
	public static (Surface Effects, AudioSurface Audio) Resolve( string name, Surface basis )
	{
		var kind = name[(name.LastIndexOf( '.' ) + 1)..];
		var surface = Surface.FindByName( kind ) ?? FindFallback( new StringToken( kind ).Value );
		int split = kind.IndexOf( '_' );
		if ( split > 0 )
		{
			kind = kind[..split];
			surface ??= Surface.FindByName( kind ) ?? FindFallback( new StringToken( kind ).Value );
		}

		var audio = Enum.TryParse<AudioSurface>( kind, true, out var material ) ? material
			: (surface ?? basis)?.AudioSurface ?? AudioSurface.Generic;
		return (surface, audio);
	}
}
