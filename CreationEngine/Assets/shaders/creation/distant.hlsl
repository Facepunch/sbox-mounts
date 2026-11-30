#ifndef CREATION_DISTANT_H
#define CREATION_DISTANT_H

// The cells of this chunk that are loaded, with a bit for each. Only those with parts for each of their cells have any.
float LoadedLand < Attribute( "LoadedLand" ); Default( 0 ); >;
float LoadedObjects < Attribute( "LoadedObjects" ); Default( 0 ); >;
float3 ChunkOrigin < Attribute( "ChunkOrigin" ); Default3( 0, 0, 0 ); >;
float CellSize < Attribute( "CellSize" ); Default( 2304 ); >;

static const int CellsPerSide = 4;

bool IsLoaded( float mask, int cell )
{
	return ((uint)mask >> (uint)cell & 1) != 0;
}

// Whether the land at a position is loaded. The game's east is the scene's right, and its north is forward.
bool IsLandLoaded( float3 position )
{
	if ( LoadedLand == 0 )
		return false;
	float3 local = position - ChunkOrigin;
	int2 cell = clamp( (int2)floor( float2( -local.y, local.x ) / CellSize ), 0, CellsPerSide - 1 );
	return IsLoaded( LoadedLand, cell.x * CellsPerSide + cell.y );
}

#endif
