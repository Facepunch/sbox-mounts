using System;

namespace Source1;

internal partial class BspFile
{
	internal readonly record struct Area( int Count, int First );
	internal readonly record struct AreaPortal( ushort Key, ushort Other, ushort First, ushort Count, int Plane );

	internal Area[] areas;
	internal AreaPortal[] portals;
	internal Vector3[] portalVertices;
	internal byte[] visibility;
	internal int ClusterCount { get; private set; }

	void ReadVisibility( Stream stream, long fileStart, (int offset, int length, int version, int uncompressedSize)[] lumps )
	{
		visibility = ReadRaw( stream, fileStart, lumps[4] );
		areas = ReadLump<Area>( stream, fileStart, lumps[20] );
		portals = ReadLump<AreaPortal>( stream, fileStart, lumps[21] );
		portalVertices = ReadLump<Vector3>( stream, fileStart, lumps[41] );
		foreach ( var area in areas )
		{
			ValidateRange( area.First, area.Count, portals.Length, "Area portals" );
			foreach ( var portal in portals.AsSpan( area.First, area.Count ) )
			{
				ValidateRange( portal.Other, 1, areas.Length, "Portal area" );
				ValidateRange( portal.Plane, 1, Planes.Length, "Portal plane" );
				ValidateRange( portal.First, portal.Count, portalVertices.Length, "Portal vertices" );
			}
		}

		if ( visibility.Length == 0 ) return;
		ReadSpatialData( stream, fileStart, lumps );
		ValidateRange( 0, 4, visibility.Length, "Visibility header" );
		ClusterCount = BitConverter.ToInt32( visibility );
		ValidateRange( 4, (long)ClusterCount * 8, visibility.Length, "Visibility directory" );
	}

	internal byte[] ReadPvs( int cluster )
	{
		if ( ClusterCount == 0 || cluster < 0 ) return null;
		ValidateRange( cluster, 1, ClusterCount, "Visibility cluster" );
		var result = new byte[(ClusterCount + 7) / 8];
		if ( !TryDecodePvs( visibility, cluster, result ) )
			throw new InvalidDataException( "Invalid BSP visibility run." );
		return result;
	}

	internal static bool TryDecodePvs( byte[] visibility, int cluster, Span<byte> result )
	{
		int offset = BitConverter.ToInt32( visibility, 4 + cluster * 8 );
		result.Clear();
		for ( int index = 0; index < result.Length; )
		{
			if ( (uint)offset >= visibility.Length ) return false;
			byte value = visibility[offset++];
			if ( value != 0 )
				result[index++] = value;
			else
			{
				if ( offset >= visibility.Length ) return false;
				int count = visibility[offset++];
				if ( count == 0 || count > result.Length - index ) return false;
				index += count;
			}
		}
		return true;
	}
}
