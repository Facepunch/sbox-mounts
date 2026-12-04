#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
#if NS2_VERTEX_COLOR
	i.vColor = v.vColor;
#endif
	return FinalizeVertex( i );
}
