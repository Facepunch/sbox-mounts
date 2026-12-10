using SourceEngine2;
using System;
using System.IO;

namespace Dota2;

public sealed class Mount : GameMount
{
	public override string Ident => "dota2";
	public override string Title => "Dota 2";
	public override long? SteamAppId => 570;
	protected override string ContentPath => "game/dota/pak01_dir.vpk";

	protected override string FindMaterial( string modelPath, string path )
	{
		var material = FindDependency( path );
		if ( material != null ) return material;
		string BesideModel() => FindDependency( "materials/" + modelPath[..(modelPath.LastIndexOf( '/' ) + 1)] + Path.GetFileName( path ) );
		if ( !path.Contains( '/' ) )
			return BesideModel();

		const string cogliacci = "materials/models/items/ringmaster/cogliacci/";
		if ( path.StartsWith( cogliacci + "wheel/", StringComparison.OrdinalIgnoreCase ) )
			return FindDependency( cogliacci + "pve/" + path[cogliacci.Length..] );

		if ( path.StartsWith( "models/heroes_staging/", StringComparison.OrdinalIgnoreCase ) )
			return FindDependency( "models/heroes/" + path["models/heroes_staging/".Length..] );

		const string staging = "materials/models/heroes_staging/";
		if ( !path.StartsWith( staging, StringComparison.OrdinalIgnoreCase ) ) return null;
		var relative = path[staging.Length..];
		material = FindDependency( "materials/models/heroes/" + relative );
		if ( material == null && relative.StartsWith( "items/", StringComparison.OrdinalIgnoreCase ) )
			material = FindDependency( "materials/models/" + relative );
		return material ?? BesideModel();
	}

	protected override string ResolveShader( string shader ) => shader switch
	{
		"ice_surface_dota.vfx" => "shaders/dota/ice_surface.shader",
		"black.vfx" => "shaders/cs2/black_unlit.shader",
		"spring_meteor.vfx" => "shaders/dota/spring_meteor.shader",
		"multiblend.vfx" => "shaders/dota/multiblend.shader",
		"hero.vfx" => "shaders/dota/hero.shader",
		"stickers.vfx" => "shaders/dota/sticker.shader",
		"refract.vfx" => "shaders/source2/refract.shader",
		"global_lit_simple.vfx" => "shaders/dota/global_lit.shader",
		"ui.vfx" or "unlit.vfx" => "shaders/unlit.shader",
		_ => base.ResolveShader( shader )
	};
}
