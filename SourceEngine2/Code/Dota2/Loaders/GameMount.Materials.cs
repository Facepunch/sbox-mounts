using Sandbox;
using System;
using System.IO;

namespace SourceEngine2.Dota2;

sealed partial class GameMount
{
	internal override string[] GetMaterialFallbacks( string modelPath, string path )
	{
		string BesideModel() => "materials/" + modelPath[..(modelPath.LastIndexOf( '/' ) + 1)] + Path.GetFileName( path );
		if ( !path.Contains( '/' ) )
			return [BesideModel()];

		const string cogliacci = "materials/models/items/ringmaster/cogliacci/";
		if ( path.StartsWith( cogliacci + "wheel/", StringComparison.OrdinalIgnoreCase ) )
			return [cogliacci + "pve/" + path[cogliacci.Length..]];

		if ( path.StartsWith( "models/heroes_staging/", StringComparison.OrdinalIgnoreCase ) )
			return ["models/heroes/" + path["models/heroes_staging/".Length..]];

		const string staging = "materials/models/heroes_staging/";
		if ( !path.StartsWith( staging, StringComparison.OrdinalIgnoreCase ) ) return [];
		var relative = path[staging.Length..];
		var hero = "materials/models/heroes/" + relative;
		return relative.StartsWith( "items/", StringComparison.OrdinalIgnoreCase )
			? [hero, "materials/models/" + relative, BesideModel()]
			: [hero, BesideModel()];
	}

	internal override void ConfigureMaterial( Material material, string shader )
	{
		if ( shader is "water_dota.vfx" or "ice_surface_dota.vfx" )
			material.Attributes.Set( "bWantsFBCopyTexture", 1 );
	}

	internal override string ResolveShader( string shader ) => shader switch
	{
		"water_dota.vfx" => "shaders/dota/water.shader",
		"ice_surface_dota.vfx" => "shaders/dota/ice_surface.shader",
		"black.vfx" => "shaders/cs2/black_unlit.shader",
		"spring_meteor.vfx" => "shaders/dota/spring_meteor.shader",
		"stickers.vfx" => "shaders/dota/sticker.shader",
		"ui.vfx" => "shaders/unlit.shader",
		_ => base.ResolveShader( shader )
	};
}
