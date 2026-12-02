using System;

namespace Source1;

internal sealed partial class SourceMaterialBuilder
{
	private Material CreateEye( bool refract, VmtParameters parameters, string resourceName )
	{
		var name = resourceName ?? $"{FullPath}.vmat";
		var material = CreateShaderMaterial( $"shaders/source1/{shaderName}.shader", resourceName );
		material.SetFeature( "F_RENDER_BACKFACES", parameters.Boolean( "$nocull" ) ? 1 : 0 );
		if ( !refract )
			Bind( "$basetexture", "$frame", "g_tSourceSclera" );
		Bind( "$iris", "$irisframe", "g_tSourceIris" );
		if ( refract )
		{
			material.Set( "g_flSourceEyeRadius", parameters.Boolean( "$raytracesphere" )
				? parameters.Float( "$eyeballradius", 0.5f ) : 0 );
			material.Set( "g_flSourceEyeClip", parameters.Boolean( "$spheretexkillcombo" ) ? 1f : 0f );
			if ( !string.IsNullOrWhiteSpace( parameters.String( "$corneatexture" ) ) )
			{
				Bind( "$corneatexture", "$corneaframe", "g_tSourceCornea" );
				material.Set( "g_flSourceParallax", parameters.Float( "$parallaxstrength", 0.25f ) );
				material.Set( "g_flSourceCorneaBump", parameters.Float( "$corneabumpstrength", 1.0f ) );
			}
			if ( !string.IsNullOrWhiteSpace( parameters.String( "$ambientoccltexture" ) ) )
			{
				Bind( "$ambientoccltexture", "$ambientocclframe", "g_tSourceEyeOcclusion" );
				material.Set( "g_vSourceEyeOcclusionColor", parameters.Vector( "$ambientocclcolor", new Vector3( 0.33f ) ) );
			}
		}
		material.Set( "g_flSourceDilation", Math.Clamp( parameters.Float( "$dilation", 0.5f ), 0, 1 ) );
		var tint = refract
			? parameters.Vector( "$color", Vector3.One ) * parameters.Vector( "$color2", Vector3.One )
			: Vector3.One;
		material.Set( "g_vSourceEyeTint", tint );
		if ( parameters.Boolean( "$halflambert" ) )
			Log.Trace( $"{name}: native s&box lighting replaces Source Half-Lambert." );
		return material;

		void Bind( string key, string frameKey, string input )
		{
			var path = parameters.String( key );
			if ( string.IsNullOrWhiteSpace( path ) )
				throw new InvalidDataException( $"{name}: eye material is missing {key}." );
			LoadSurfaceTexture( path, parameters.Integer( frameKey ) ).Bind( material, input, clamp: key == "$iris" );
		}
	}
}
