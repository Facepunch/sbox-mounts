using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Builds a Sandbox material on the standard shader from one resolved MATD:
/// diffuse -> g_tColor, normal -> g_tNormal, Packing=2 (generic: tangent-space normal in RG,
/// opacity in diffuse alpha). Translucent/alpha-test features follow the Sims shader classes
/// (Translucent glass/particle shaders blend; Phong/Instanced/Rug cut out).</summary>
public sealed class MaterialLoader( ResolvedMaterial material ) : ResourceLoader<TheSims4Mount>
{
	protected override object Load()
	{
		if ( material.Definition == null ) return null;
		var result = Material.Create( Path, "shaders/standard.shader" );
		if ( result == null ) return null;

		result.Set( "Packing", 2 );
		SetTexture( result, "g_tColor", material.Diffuse );
		SetTexture( result, "g_tNormal", material.Normal );

		if ( ShaderNames.Translucent.Contains( material.ShaderHash ) )
			result.SetFeature( "F_TRANSLUCENT", 1 );
		else if ( ShaderNames.AlphaTest.Contains( material.ShaderHash ) )
			result.SetFeature( "F_ALPHA_TEST", 1 );

		return result;
	}

	static void SetTexture( Material target, string param, TgiKey? key )
	{
		if ( key is not { } tgi ) return;
		var texture = Texture.Load( TheSims4Mount.TextureMountPath( tgi ) );
		if ( texture is { IsError: false } )
			target.Set( param, texture );
	}
}
