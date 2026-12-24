using System;

namespace BlackOps2.Formats;

/// <summary>An opening between two rooms.</summary>
/// <param name="To">The room behind it.</param>
/// <param name="Corners">Three numbers each.</param>
public readonly record struct ZonePortal( int To, float[] Corners );

/// <summary>A room, or a part of the outside. The game only shows what's in those that can be seen through the openings between them.</summary>
/// <param name="Surfaces">The numbers of the level's surfaces in there.</param>
/// <param name="Models">The numbers of the props in there. They can be in more than one.</param>
public readonly record struct ZoneCell( float[] Low, float[] High, int[] Surfaces, int[] Models, ZonePortal[] Portals );

/// <summary>What a level is split into, to not have to show all of it.</summary>
public sealed class ZoneCells
{
	const int CellSize = 48, TreeSize = 40, PortalSize = 92, PlaneSize = 20;

	public ZoneCell[] All = [];
	/// <summary>Four numbers for each: which way it faces, and how far it is.</summary>
	float[] _planes = [];
	/// <summary>Which side of which plane leads where, or the number of a room.</summary>
	ushort[] _nodes = [];

	/// <summary>The room that a place is in, or a negative number if it's inside of a wall.</summary>
	public int Find( float x, float y, float z )
	{
		int at = 0;
		while ( at < _nodes.Length )
		{
			int plane = (_nodes[at] - All.Length - 1) * 4;
			if ( plane < 0 ) return _nodes[at] - 1;
			if ( plane >= _planes.Length || at + 1 >= _nodes.Length ) return -1;
			bool front = _planes[plane] * x + _planes[plane + 1] * y + _planes[plane + 2] * z - _planes[plane + 3] > 0;
			at += front ? 2 : _nodes[at + 1];
		}
		return -1;
	}

	internal static ZoneCells Read( Zone zone, ZonePtr at, int surfaceCount )
	{
		var cells = new ZoneCells();
		if ( zone.Pointer( at.At( 392 ) ) is not { } first || zone.Pointer( at.At( PlanesAt ) ) is not { } planes || zone.Pointer( at.At( PlanesAt + 4 ) ) is not { } nodes ) return cells;
		cells._planes = new float[zone.U32( at.At( 8 ) ) * 4];
		for ( int i = 0; i < cells._planes.Length; i++ ) cells._planes[i] = zone.F32( planes.At( i / 4 * PlaneSize + i % 4 * 4 ) );
		cells._nodes = new ushort[zone.U32( at.At( 12 ) )];
		for ( int i = 0; i < cells._nodes.Length; i++ ) cells._nodes[i] = zone.U16( nodes.At( i * 2 ) );

		var sorted = zone.Pointer( at.At( 864 ) );
		cells.All = new ZoneCell[zone.U32( at.At( 372 ) )];
		for ( int i = 0; i < cells.All.Length; i++ )
		{
			var cell = first.At( i * CellSize );
			int[] surfaces = [], models = [];
			if ( zone.U32( cell.At( 24 ) ) > 0 && zone.Pointer( cell.At( 28 ) ) is { } tree )
			{
				// The first one has all that the others split up further
				int from = (int)zone.U32( tree.At( 28 ) ) & 0xFFFF;
				surfaces = new int[zone.U16( tree.At( 26 ) )];
				for ( int k = 0; k < surfaces.Length; k++ ) surfaces[k] = sorted is { } order && from + k < surfaceCount ? zone.U16( order.At( (from + k) * 2 ) ) : from + k;
				if ( zone.Pointer( tree.At( 32 ) ) is { } props )
				{
					models = new int[zone.U16( tree.At( 30 ) )];
					for ( int k = 0; k < models.Length; k++ ) models[k] = zone.U16( props.At( k * 2 ) );
				}
			}
			var openings = zone.Pointer( cell.At( 36 ) );
			var portals = new ZonePortal[openings is null ? 0 : zone.U32( cell.At( 32 ) )];
			for ( int k = 0; k < portals.Length; k++ )
			{
				var portal = openings.Value.At( k * PortalSize );
				var corners = zone.Pointer( portal.At( 36 ) ) is { } points ? ZoneLight.Floats( zone, points, zone.U8( portal.At( 40 ) ) * 3 ) : [];
				portals[k] = new( zone.Pointer( portal.At( 32 ) ) is { } to ? (to.Offset - first.Offset) / CellSize : -1, corners );
			}
			cells.All[i] = new( ZoneLight.Floats( zone, cell, 3 ), ZoneLight.Floats( zone, cell.At( 12 ), 3 ), surfaces, models, Array.FindAll( portals, x => x.To >= 0 && x.To < cells.All.Length && x.Corners.Length > 8 ) );
		}
		return cells;
	}

	const int PlanesAt = 376;
}
