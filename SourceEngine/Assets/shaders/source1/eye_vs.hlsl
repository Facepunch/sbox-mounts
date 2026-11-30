#include "common/vertex.hlsl"

StructuredBuffer<float4> g_SourceEyeAxes < Attribute( "SourceEyeAxes" ); >;
bool g_bSourceEyeTracking < Attribute( "SourceEyeTracking" ); Default( 0 ); >;

PixelInput MainVs( VertexInput v )
{
	PixelInput o = ProcessVertex( v );
	if ( g_bSourceEyeTracking )
	{
		uint index = uint( v.vEyePositionAndIndex.w ) * 2;
		float3 pos = v.vEyePositionAndIndex.xyz;
		o.vTextureCoords.zw = 0.5 + float2( dot( pos, g_SourceEyeAxes[index].xyz ), dot( pos, g_SourceEyeAxes[index + 1].xyz ) );
	}
	return FinalizeVertex( o );
}
