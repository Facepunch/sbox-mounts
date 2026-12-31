namespace FromSoftware;

/// <summary>
/// A material made from a texture and the maps next to it, for building with. Which definition the game would use is only
/// known from its models, so this is the usual one: solid, and with a map of roughness and metal.
/// </summary>
class MaterialLoader( string texture ) : ResourceLoader<GameMount>
{
	/// <summary>What the names of the maps that belong to a texture end with.</summary>
	public const string NormalSuffix = "_n", MaterialSuffix = "_s";

	/// <summary>What nearly every material of the game darkens its color by. The shader expects it, see UsualTint there.</summary>
	const float UsualTint = 0.6f;

	protected override object Load()
	{
		var material = Material.Create( Path, MaterialLibrary.Shader );
		material.Set( "g_tColor", Find( "" ) ?? Texture.White );
		material.Set( "g_tNormal", Find( NormalSuffix ) ?? MaterialLibrary.FlatNormal );
		material.Set( "g_tMaterial", Find( MaterialSuffix ) ?? MaterialLibrary.Rough );
		material.Set( "g_tColor2", Texture.White );
		material.Set( "g_tNormal2", MaterialLibrary.FlatNormal );
		material.Set( "g_tMaterial2", MaterialLibrary.Rough );
		material.Set( "g_flLayers", 1f );
		material.Set( "g_flVertexColors", 0f );
		material.Set( "g_vDiffuseTint", new Vector3( UsualTint ) );
		material.Set( "g_vMetalTint", new Vector3( UsualTint ) );
		return material;
	}

	Texture Find( string suffix ) => Host.HasTexture( texture + suffix ) ? Texture.Load( $"mount://{Host.Ident}/{texture}{suffix}.vtex", false ) : null;
}
