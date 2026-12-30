using System;
using System.Collections.Generic;
using System.IO;

namespace REEngine.DeadRising;

internal static class Foliage
{
	// FOL groups transforms by mesh and material. Each group contains
	// position, orientation and scale in the same order as a scene node.
	internal static IEnumerable<SceneFile.Instance> Read( byte[] bytes, MapPlacement parent )
	{
		var data = new AssetData( bytes );
		if ( data.I32( 0 ) != 0x004c4f46 || data.I32( 4 ) != 230913255 )
			throw new InvalidDataException( "Unsupported foliage file." );

		int groups = data.I32( 8 );
		if ( groups is < 0 or > 4096 ) throw new InvalidDataException( "Invalid foliage groups." );
		int table = data.Address( 40, groups * 56 );
		for ( int i = 0; i < groups; ++i )
		{
			int group = table + i * 56;
			int count = data.I32( group );
			if ( count == 0 ) continue;
			if ( data.I32( group + 28 ) != 15 || count is < 0 or > 200000 )
				throw new InvalidDataException( "Invalid foliage transforms." );

			string mesh = Path( data, group + 40 );
			string material = Path( data, group + 48 );
			int start = data.Address( group + 32, count * 48 );
			for ( int j = 0; j < count; ++j )
			{
				int p = start + j * 48;
				// A few original plots have individual non-finite records.
				var q = MapPlacement.Vector( bytes, p + 16 );
				float w = BitConverter.ToSingle( bytes, p + 28 );
				float length = q.LengthSquared + w * w;
				if ( !float.IsFinite( length ) || length is < 0.98f or > 1.02f ||
					!float.IsFinite( MapPlacement.Vector( bytes, p ).LengthSquared ) ||
					!float.IsFinite( MapPlacement.Vector( bytes, p + 32 ).LengthSquared ) ) continue;

				yield return new( mesh, material, parent.Combine( MapPlacement.Read( bytes, p ) ) );
			}
		}
	}

	static string Path( AssetData data, int offset ) => data.Name( offset, true ).Replace( '\\', '/' ).ToLowerInvariant();
}

// STM8 uses indices relative to the draw's vertex base and pointers
// relative to byte 16 for the material names and level tables.
internal sealed class TreeMesh
{
	internal readonly record struct Draw( string Material, int Index, int Count, int Start, int Vertices );
	internal readonly List<Draw[]> Levels = new();

	internal TreeMesh( AssetData data )
	{
		if ( data.I32( 0 ) != 0x384d5453 ) throw new InvalidDataException( "Expected STM8." );
		int header = data.Range( data.I32( 12 ), 16 );
		int vertices = data.Range( data.I32( header + 8 ), data.I32( header ) );
		int indices = data.Range( data.I32( header + 12 ), data.I32( header + 4 ) );
		int levels = data.Byte( 81 ), materials = data.Byte( 82 );
		if ( vertices + data.I32( header ) > indices || levels is 0 or > 16 || materials == 0 )
			throw new InvalidDataException( "Invalid tree buffers." );

		int Pointer( int address, int size ) => data.Range( 16L + data.Address( address, 0 ), size );
		int lods = Pointer( 112, levels * 8 );
		int table = Pointer( 120, materials * 8 );
		for ( int i = 0; i < levels; ++i )
		{
			int level = Pointer( lods + i * 8, 16 );
			int count = data.I32( level );
			if ( count is < 1 or > 512 ) throw new InvalidDataException( "Invalid tree draw count." );
			data.Range( level + 16, count * 32 );
			var draws = new Draw[count];
			for ( int j = 0; j < count; ++j )
			{
				int part = level + 16 + j * 32;
				int length = data.I32( part );
				int first = data.I32( part + 4 );
				int start = data.I32( part + 8 );
				int material = data.Byte( part + 28 );
				if ( length is <= 0 or > 1500000 || length % 3 != 0 || first < 0 || start < 0 || material >= materials ||
					first + (long)length > data.I32( header + 4 ) / 2 )
					throw new InvalidDataException( "Invalid tree draw range." );
				int index = indices + 2 * first;
				int maximum = 0;
				for ( int k = 0; k < length; ++k ) maximum = Math.Max( maximum, data.U16( index + 2 * k ) );
				if ( start + (long)maximum >= data.I32( header ) / 16 ) throw new InvalidDataException( "Invalid tree vertex." );
				draws[j] = new( data.Name( table + 8 * material, true, 16 ), index, length, vertices + start * 16, maximum + 1 );
			}
			Levels.Add( draws );
		}
	}
}
