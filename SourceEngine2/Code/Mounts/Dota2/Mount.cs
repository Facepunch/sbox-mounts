using SourceEngine2;
using System;
using System.IO;

namespace Dota2;

sealed class Mount : GameMount
{
	public override string Ident => "dota2";
	public override string Title => "Dota 2";
	public override long? SteamAppId => 570;
	protected override string ContentPath => "game/dota/pak01_dir.vpk";

	protected override string[] GetMaterialFallbacks( string modelPath, string path )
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

	protected override string ResolveShader( string shader ) => shader switch
	{
		"ice_surface_dota.vfx" => "shaders/dota/ice_surface.shader",
		"black.vfx" => "shaders/cs2/black_unlit.shader",
		"spring_meteor.vfx" => "shaders/dota/spring_meteor.shader",
		"stickers.vfx" => "shaders/dota/sticker.shader",
		"ui.vfx" => "shaders/unlit.shader",
		_ => base.ResolveShader( shader )
	};
}
