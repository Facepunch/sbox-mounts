using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Builds a Sandbox material from one resolved MATD on the simple_color shader
/// (the Quake mount's proven in-world path: diffuse via g_tColor).
/// Textures are derived children resolved lazily via ResolveChild.</summary>
public sealed class MaterialLoader( ResolvedMaterial material ) : ResourceLoader<TheSims4Mount>
{
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		return name switch
		{
			"diffuse.vtex" when material.Diffuse is { } diffuse => new TextureLoader( diffuse ),
			"normal.vtex" when material.Normal is { } normal => new TextureLoader( normal ),
			"specular.vtex" when material.Specular is { } specular => new TextureLoader( specular ),
			"alpha.vtex" when material.Alpha is { } alpha => new TextureLoader( alpha ),
			_ => null,
		};
	}

	protected override object Load()
	{
		if ( material.Definition == null ) return null;
		var result = Material.Create( Path, "simple_color" );
		if ( result == null ) return null;

		if ( material.Diffuse != null ) SetTexture( result, "g_tColor", "diffuse.vtex" );

		return result;
	}

	void SetTexture( Material target, string param, string childName )
	{
		var texture = Texture.Load( $"{Path}/{childName}" );
		if ( texture is { IsError: false } )
			target.Set( param, texture );
	}
}
