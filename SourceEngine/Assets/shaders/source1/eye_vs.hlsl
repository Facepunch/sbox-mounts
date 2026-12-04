#include "sbox/vertex.slangh"

StructuredBuffer<float4> g_SourceEyeAxes < Attribute( "SourceEyeAxes" ); >;
bool g_bSourceEyeTracking < Attribute( "SourceEyeTracking" ); Default( 0 ); >;
int g_nSourceEyeSphereOffset < Attribute( "SourceEyeSphereOffset" ); Default( 0 ); >;

PixelInput SourceEyeVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	#if S_SOURCE_EYE_REFRACT
		o.vEyeCenterScale = 0;
		o.vEyeWorldU = 0;
		o.vEyeWorldV = 0;
	#endif
	if ( g_bSourceEyeTracking )
	{
		uint index = uint( v.vEyePositionAndIndex.w ) * 2;
		float3 pos = v.vEyePositionAndIndex.xyz;
		o.vTextureCoords.zw = 0.5 + float2( dot( pos, g_SourceEyeAxes[index].xyz ), dot( pos, g_SourceEyeAxes[index + 1].xyz ) );
		if ( g_nSourceEyeSphereOffset > 0 )
		{
			uint sphere = g_nSourceEyeSphereOffset + 3 * uint( v.vEyePositionAndIndex.w );
			float4 center = g_SourceEyeAxes[sphere];
			float3 worldU = g_SourceEyeAxes[sphere + 1].xyz;
			float3 worldV = g_SourceEyeAxes[sphere + 2].xyz;
			if ( center.w > 0 )
			{
				// Source projects onto the animated eye mesh, including its facial flex deltas.
				float3 delta = o.vPositionWs - center.xyz;
				#if S_SOURCE_EYE_REFRACT
					// EyeRefract shades the cornea with a radial normal even when the socket flexes.
					if ( dot( delta, delta ) > 1e-12 ) o.vNormalWs = normalize( delta );
				#endif
				o.vTextureCoords.zw = 0.5 + float2( dot( delta, worldU ), dot( delta, worldV ) ) / center.w;
			}
			#if S_SOURCE_EYE_REFRACT
				o.vEyeCenterScale = center;
				o.vEyeWorldU = worldU;
				o.vEyeWorldV = worldV;
			#endif
		}
	}
	return FinalizeVertex( o );
}
