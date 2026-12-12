using System;

namespace SithEngine;

public sealed class MatMaterialLoader( string textureUrl, bool translucent = false ) : ResourceLoader<SithMount>
{
	protected override object Load()
	{
		var material = Material.Create( Path, "shaders/sith.shader" );
		if ( material is null )
			return null;

		material.Set( "Color", Texture.Load( textureUrl ) );
		if ( translucent )
			material.SetFeature( "F_TRANSLUCENT", 1 );

		return material;
	}
}
