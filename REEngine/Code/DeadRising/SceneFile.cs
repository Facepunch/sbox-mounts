using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace REEngine.DeadRising;

// SCN 21 and PFB 18 store parent links in the outer header. The
// component directory in RSZ 16 determines the order of the value records.
internal sealed class SceneFile
{
	internal readonly record struct Instance( string Path, string Material, MapPlacement Placement );
	readonly record struct Node( int Index, int Parent, int First );
	readonly record struct ObjectData( int Offset, int Transform );
	readonly AssetData data;

	internal readonly List<Instance> Models = new();
	internal readonly List<string> Children = new();
	internal readonly List<string> Layouts = new();

	static int Align( int offset, int alignment = 4 ) => (offset + alignment - 1) & -alignment;

	internal SceneFile( byte[] bytes )
	{
		data = new( bytes );
		bool prefab = data.I32( 0 ) == 0x00424650;
		if ( !prefab && data.I32( 0 ) != 0x004e4353 ) throw new InvalidDataException( "Expected SCN or PFB." );
		int count = data.I32( 4 );
		int rsz = data.Address( prefab ? 48 : 56, 48 );
		if ( data.I32( rsz ) != 0x005a5352 || data.I32( rsz + 4 ) != 16 ||
			count is < 0 or > 100000 || rsz < (prefab ? 56 + 12 * count : 64 + 32 * count) )
			throw new InvalidDataException( "Invalid scene header." );

		if ( !prefab )
		{
			int users = data.I32( 20 );
			if ( users is < 0 or > 100000 ) throw new InvalidDataException( "Invalid scene links." );
			int links = data.Address( 48, users * 16 );
			for ( int i = 0; i < users; ++i )
			{
				string path = data.Name( links + i * 16 + 8, true ).Replace( '\\', '/' ).ToLowerInvariant();
				if ( path.StartsWith( "scene/userdata/itemlayout/" ) || path.StartsWith( "scene/userdata/modellayout/" ) )
					Layouts.Add( path );
			}
		}

		int numObjects = data.I32( rsz + 8 );
		int numInstances = data.I32( rsz + 12 );
		int directory = rsz + data.Address( rsz + 24, 0 );
		int start = rsz + data.Address( rsz + 32, 0 );
		if ( numObjects < count || numInstances < count || directory < rsz + 48 + 4L * numObjects ||
			start < directory + 8L * numInstances || start > bytes.Length )
			throw new InvalidDataException( "Invalid scene directory." );

		var nodes = new List<Node>( count );
		for ( int i = 0; i < count; ++i )
		{
			int offset = prefab ? 56 + 12 * i : 80 + 32 * i;
			int index = data.I32( offset );
			int parent = data.I32( offset + 4 );
			if ( index < 0 || index >= numObjects ) throw new InvalidDataException( "Invalid game object." );
			int instance = data.I32( rsz + 48 + 4 * index );
			if ( instance < 0 || instance >= numInstances - 1 ||
				data.I32( directory + 8 * instance ) != unchecked((int)0xc902a417) ||
				data.I32( directory + 8 * instance + 8 ) != unchecked((int)0xdfac3046) )
				throw new InvalidDataException( "Expected an object and its transform." );
			nodes.Add( new( index, parent, instance ) );
		}
		nodes.Sort( ( a, b ) => a.First.CompareTo( b.First ) );

		var records = new List<ObjectData>( count );
		for ( int at = start; at <= bytes.Length - 76; at += 4 )
		{
			if ( !ObjectAt( at, out int transform ) ) continue;
			// A string belonging to the previous component can be adjacent
			// to the object's name. Both candidates point at the same pose.
			if ( records.Count > 0 && records[^1].Transform == transform ) records[^1] = new( at, transform );
			else records.Add( new( at, transform ) );
		}
		if ( records.Count != count ) throw new InvalidDataException( "Scene transform count does not match the directory." );

		var parents = new Dictionary<int, (int Parent, MapPlacement Local)>();
		var resolved = new Dictionary<int, MapPlacement>();
		for ( int i = 0; i < count; ++i )
			parents.Add( nodes[i].Index, (nodes[i].Parent, MapPlacement.Read( bytes, records[i].Transform )) );

		MapPlacement World( int index, int depth = 0 )
		{
			if ( resolved.TryGetValue( index, out var value ) ) return value;
			if ( !parents.TryGetValue( index, out var record ) ) return MapPlacement.Identity;
			if ( depth > 256 ) throw new InvalidDataException( "Cyclic scene graph." );
			return resolved[index] = World( record.Parent, depth + 1 ).Combine( record.Local );
		}

		int current = -1;
		for ( int at = start; at <= bytes.Length - 16; at += 4 )
		{
			while ( current + 1 < records.Count && records[current + 1].Offset <= at ) ++current;
			if ( !StringEnd( at, out int end ) || end - at < 16 ) continue;
			string path = Text( at, end );
			if ( path.EndsWith( ".scn" ) && path.StartsWith( "scene/location/" ) )
				Children.Add( path );
			if ( current < 0 || !path.Contains( '/' ) ||
				!(path.EndsWith( ".mesh" ) || path.EndsWith( ".fol" ) || path.EndsWith( ".stmesh" )) ) continue;
			string material = "";
			int next = Align( end );
			if ( StringEnd( next, out int finish ) )
			{
				var file = Text( next, finish );
				if ( file.EndsWith( ".mdf2" ) ) material = file;
			}
			Models.Add( new( path, material, World( nodes[current].Index ) ) );
		}
	}

	string Text( int at, int end ) => Encoding.Unicode.GetString( data.Bytes, at + 4, end - at - 6 )
		.Replace( '\\', '/' ).ToLowerInvariant();

	bool StringEnd( int at, out int end )
	{
		end = 0;
		if ( at < 0 || at > data.Length - 4 ) return false;
		int count = data.I32( at );
		if ( count is < 1 or > 384 ) return false;
		end = at + 4 + count * 2;
		if ( end > data.Length || data.U16( end - 2 ) != 0 ) return false;
		for ( int p = at + 4; p < end - 2; p += 2 )
			if ( data.U16( p ) < 32 ) return false;
		return true;
	}

	// Component sizes vary, and lists and strings are interleaved with
	// numeric fields. Locate only paired game object and transform records.
	bool ObjectAt( int at, out int pose )
	{
		pose = 0;
		if ( !StringEnd( at, out int name ) || name == at + 6 || !StringEnd( Align( name ), out int tag ) ) return false;
		if ( tag > data.Length - 8 || data.Byte( tag ) > 1 || data.Byte( tag + 1 ) > 1 ) return false;
		pose = Align( Align( tag + 2 ) + 4, 16 );
		if ( pose > data.Length - 56 || !StringEnd( pose + 48, out int end ) || end > data.Length - 4 ) return false;
		for ( int i = 0; i < 4; ++i )
			if ( data.Byte( end + i ) > 1 ) return false;
		var q = MapPlacement.Vector( data.Bytes, pose + 16 );
		float w = BitConverter.ToSingle( data.Bytes, pose + 28 );
		return q.LengthSquared + w * w is > 0.98f and < 1.02f;
	}
}
