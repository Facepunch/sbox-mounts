using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Builds a Sandbox material on the standard shader from one resolved MATD:
/// diffuse -> g_tColor, normal -> g_tNormal, Packing=2 (generic: tangent-space normal in RG,
/// opacity in diffuse alpha). Translucent/alpha-test features follow the Sims shader classes
/// (translucent glass/particle shaders blend; Phong/Instanced/Rug cut out).
/// Textures are derived children ("diffuse.vtex", "normal.vtex", "specular.vtex",
/// "alpha.vtex") resolved lazily via ResolveChild.</summary>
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
		var result = Material.Create( Path, "shaders/standard.shader" );
		if ( result == null ) return null;

		result.Set( "Packing", 2 );
		if ( material.Diffuse != null ) SetTexture( result, "g_tColor", "diffuse.vtex" );
		if ( material.Normal != null ) SetTexture( result, "g_tNormal", "normal.vtex" );

		if ( ShaderNames.Translucent.Contains( material.ShaderHash ) )
			result.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( ShaderNames.AlphaTest.Contains( material.ShaderHash ) )
			result.SetFeature( "F_ALPHA_TEST", 1 );

		return result;
	}

	void SetTexture( Material target, string param, string childName )
	{
		var texture = Texture.Load( $"{Path}/{childName}" );
		if ( texture is { IsError: false } )
			target.Set( param, texture );
	}
}
