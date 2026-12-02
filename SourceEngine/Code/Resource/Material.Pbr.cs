namespace Source1;

internal sealed partial class SourceMaterialBuilder
{
	private Material CreatePbr( string name )
	{
		var material = CreateShaderMaterial( "shaders/source1/pbr.shader", name );
		material.SetFeature( "F_TRANSLUCENT", parameters.Boolean( "$translucent" ) ? 1 : 0 );
		material.SetFeature( "F_ALPHA_TEST", parameters.Boolean( "$alphatest" ) ? 1 : 0 );
		material.SetFeature( "F_RENDER_BACKFACES", parameters.Boolean( "$nocull" ) ? 1 : 0 );
		material.Set( "g_flSourceAlphaTestReference", parameters.Float( "$alphatestreference", 0.5f ) );

		Load( "$basetexture", "$frame" )?.Bind( material, "g_tColor" );
		var normal = Load( "$bumpmap", "$bumpframe" );
		normal?.Bind( material, "g_tNormal" );
		material.Set( "g_flSourceHasNormal", normal is not null );
		material.Set( "g_flSourceNormalXY", normal?.Header.HiResFormat == VtfFormat.UV88 );
		var mrao = Load( "$mraotexture", "$mraoframe" );
		mrao?.Bind( material, "g_tMrao" );
		material.Set( "g_flSourceHasMrao", mrao is not null );
		var emission = Load( "$emissiontexture", "$emissionframe" );
		emission?.Bind( material, "g_tEmission" );
		material.Set( "g_flSourceHasEmission", emission is not null );
		return material;

		SurfaceTexture Load( string key, string frame ) => parameters.String( key ) is { Length: > 0 } path
			? LoadSurfaceTexture( path, parameters.Integer( frame ) ) : null;
	}
}
