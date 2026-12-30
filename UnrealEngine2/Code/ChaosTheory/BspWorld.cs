using System;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal sealed class BspWorld
{
	internal readonly record struct Node( int First, int Surface, int Count );
	internal readonly record struct Surface( string Material, int Origin, int Normal, int U, int V );

	internal Vector3[] Vectors { get; }
	internal Vector3[] Points { get; }
	internal Node[] Nodes { get; }
	internal Surface[] Surfaces { get; }
	internal int[] Vertices { get; }

	internal BspWorld( BinaryReader reader, long end, Func<int, string> materialKey, bool editor, bool versus = false )
	{
		var stream = reader.BaseStream;
		void Skip( int size )
		{
			if ( size < 0 || size > end - stream.Position ) throw new InvalidDataException( "Invalid BSP record." );
			stream.Position += size;
		}

		Skip( 41 ); // Primitive bounds
		Vectors = ReadVectors();
		Points = ReadVectors();
		Nodes = new Node[Count( versus ? 87 : 95 )];
		for ( int i = 0; i < Nodes.Length; i++ )
		{
			Skip( versus ? 25 : 37 ); // Plane and node flags
			int first = reader.ReadIndex(), surface = reader.ReadIndex();
			for ( int j = 0; j < 5; j++ ) reader.ReadIndex();
			Skip( 34 ); // Leaves and zones
			Nodes[i] = new( first, surface, reader.ReadByte() );
			Skip( versus ? 20 : 16 );
		}

		Surfaces = new Surface[Count( versus ? 33 : 80 )];
		for ( int i = 0; i < Surfaces.Length; i++ )
		{
			int id = reader.ReadIndex();
			uint flags = reader.ReadUInt32();
			string material = (flags & 1) != 0 ? null : materialKey( id );
			if ( material?.Contains( "dontrender" ) == true ) material = null;
			Surfaces[i] = new( material, Index( Points.Length ), Index( Vectors.Length ), Index( Vectors.Length ), Index( Vectors.Length ) );
			if ( !versus )
			{
				for ( int j = 0; j < 3; j++ ) reader.ReadIndex();
				Skip( 24 ); // Plane and texture pan
				for ( int j = 0; j < 4; j++ ) reader.ReadIndex();
				Skip( editor ? 8 : 40 );
				continue;
			}
			Skip( 24 );
			if ( !editor && (flags & 0x0c000000) == 0 ) continue;
			Skip( 48 + Count( 12 ) * 12 + 4 );
			for ( int j = 0; j < 6; j++ ) reader.ReadIndex();
			Skip( 8 );
			if ( editor )
			{
				reader.ReadIndex();
				reader.ReadIndex();
			}
		}

		Vertices = new int[Count( 2 )];
		for ( int i = 0; i < Vertices.Length; i++ )
		{
			Vertices[i] = reader.ReadIndex();
			reader.ReadIndex(); // Shared side
		}
		// Unused slots in the vertex pool can contain -1. Only validate
		// point references in the ranges owned by live nodes.
		foreach ( var node in Nodes )
		{
			if ( node.First < 0 || node.First > Vertices.Length - node.Count || (uint)node.Surface >= Surfaces.Length )
				throw new InvalidDataException( "Invalid BSP polygon." );
			for ( int j = 0; j < node.Count; j++ )
				if ( (uint)Vertices[node.First + j] >= Points.Length ) throw new InvalidDataException( "Invalid BSP vertex." );
		}
		if ( stream.Position > end ) throw new InvalidDataException( "Truncated BSP model." );

		int Count( int stride )
		{
			int n = reader.ReadIndex();
			if ( n is < 0 or > 2000000 || n > (end - stream.Position) / stride )
				throw new InvalidDataException( "Invalid BSP count." );
			return n;
		}

		int Index( int count )
		{
			int index = reader.ReadIndex();
			return (uint)index < count ? index : throw new InvalidDataException( "Invalid BSP index." );
		}

		Vector3[] ReadVectors()
		{
			var points = new Vector3[Count( 12 )];
			for ( int i = 0; i < points.Length; i++ ) points[i] = Level.ReadVector( reader );
			return points;
		}
	}
}
