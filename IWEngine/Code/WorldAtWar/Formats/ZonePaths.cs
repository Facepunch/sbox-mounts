using System;

namespace IWEngine.WorldAtWar.Formats;

/// <summary>A place that zombies can walk by.</summary>
/// <param name="IsStart">A jump, climb or drop begins here.</param>
/// <param name="Links">Which ones it leads to, and how far that is.</param>
public readonly record struct ZoneNode( float X, float Y, float Z, bool IsStart, bool IsEnd, (int To, float Cost)[] Links );

/// <summary>The net of ways that the game's own zombies go by.</summary>
static class ZonePaths
{
	const int NodeSize = 128, LinkSize = 12, Start = 16, End = 17;

	internal static ZoneNode[] Read( Zone zone, ZonePtr at )
	{
		int count = (int)zone.U32( at.At( 4 ) );
		if ( count <= 0 || zone.Pointer( at.At( 8 ) ) is not { } first ) return [];
		var nodes = new ZoneNode[count];
		for ( int i = 0; i < count; i++ )
		{
			var node = first.At( i * NodeSize );
			var links = new (int, float)[zone.U16( node.At( 62 ) )];
			if ( zone.Pointer( node.At( 64 ) ) is not { } link ) links = [];
			else for ( int k = 0; k < links.Length; k++ ) links[k] = (zone.U16( link.At( k * LinkSize + 4 ) ), zone.F32( link.At( k * LinkSize ) ));
			uint kind = zone.U32( node );
			nodes[i] = new( zone.F32( node.At( 20 ) ), zone.F32( node.At( 24 ) ), zone.F32( node.At( 28 ) ), kind == Start, kind == End, Array.FindAll( links, x => x.Item1 < count ) );
		}
		return nodes;
	}
}
