using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// A short-lived reader owning one PC PE data section. No image mapping or code execution.
// Node offsets use .data. Object and action offsets use the embedded big-endian block.
internal sealed partial class LevelData
{
	readonly byte[] data;
	readonly int address;
	readonly int header;
	readonly int geometry;
	readonly int objectOrigin;

	internal int Count { get; }
	int Block => Pointer( header + 60 );
	int BlockEnd => Pointer( header + 48 );

	internal static LevelData Read( Stream source )
	{
		using var reader = new BinaryReader( source, System.Text.Encoding.UTF8, true );
		Require( source.Length is >= 128 and <= 8 * 1024 * 1024 );
		Require( reader.ReadUInt16() == 0x5a4d );
		source.Position = 60;
		int pe = reader.ReadInt32();
		Require( pe >= 64 && pe <= source.Length - 248 );
		source.Position = pe;
		Require( reader.ReadUInt32() == 0x4550 && reader.ReadUInt16() == 0x14c );
		int sections = reader.ReadUInt16();
		source.Position = pe + 20;
		Require( sections == 5 && reader.ReadUInt16() == 224 );
		source.Position = pe + 24;
		Require( reader.ReadUInt16() == 0x10b );
		source.Position = pe + 52;
		int image = reader.ReadInt32();
		for ( int i = 0; i < sections; i++ )
		{
			source.Position = pe + 248 + i * 40;
			if ( reader.ReadUInt64() != 0x617461642eUL ) continue; // .data
			reader.ReadInt32();
			int rva = reader.ReadInt32();
			int size = reader.ReadInt32();
			int start = reader.ReadInt32();
			Require( size >= 72 && start >= pe + 448 && start <= source.Length - size );
			Require( image > 0 && rva > 0 && (long)image + rva + size <= int.MaxValue );
			source.Position = start;
			var bytes = new byte[size];
			source.ReadExactly( bytes );
			return new LevelData( bytes, image + rva );
		}
		throw new InvalidDataException( "Missing level data section" );
	}

	LevelData( byte[] bytes, int origin )
	{
		data = bytes;
		address = origin;
		header = data.AsSpan().IndexOf( "btSL"u8 );
		Require( header >= 0 && header % 4 == 0 && header <= data.Length - 72 );
		Require( data.AsSpan( header + 4 ).IndexOf( "btSL"u8 ) < 0 );
		geometry = Pointer( header + 40 );
		int extent = Pointer( header + 44 ) - geometry;
		Require( extent >= 44 && extent % 44 is 0 or 4 );
		Count = extent / 44;
		objectOrigin = FindObjectOrigin();
	}

	static void Require( bool valid )
	{
		if ( !valid ) throw new InvalidDataException( "Invalid PC level record" );
	}

	ReadOnlySpan<byte> Slice( int offset, int length )
	{
		Require( offset >= 0 && length >= 0 && offset <= data.Length - length );
		return data.AsSpan( offset, length );
	}

	int Word( int offset ) => BinaryPrimitives.ReadInt32LittleEndian( Slice( offset, 4 ) );
	int Big( int offset ) => BinaryPrimitives.ReadInt32BigEndian( Slice( offset, 4 ) );

	int Pointer( int offset )
	{
		int value = Word( offset );
		Require( value >= address && value - address < data.Length && value % 4 == 0 );
		return value - address;
	}

	Vector3 Position( int offset, bool big = false )
	{
		float Component( int p ) => BitConverter.Int32BitsToSingle( big ? Big( p ) : Word( p ) );
		var v = new Vector3( Component( offset ), Component( offset + 4 ), Component( offset + 8 ) );
		Require( float.IsFinite( v.x ) && float.IsFinite( v.y ) && float.IsFinite( v.z ) );
		return v;
	}

	int Record( int index )
	{
		Require( (uint)index < Count );
		return geometry + 44 * index;
	}

	// Preserve native order. The fourth argument of command 7 is not a vertex.
	internal readonly record struct Face( Vector3 A, Vector3 B, Vector3 C, Vector3 D, int Corners, int Parameter );

	internal readonly record struct SurfacePoint( Vector3 Position, Vector2 UV, Color32 Color );
	internal delegate void Polygon( SurfacePoint a, SurfacePoint b, SurfacePoint c, SurfacePoint d, int count, int parameter );

	internal int Picture( int index )
	{
		int field = Record( index ) + 36;
		if ( Word( field ) == 0 ) return -1;
		int material = Pointer( field );
		if ( Word( material + 8 ) == 0 ) return -1;
		int descriptor = Pointer( material + 8 );
		Require( descriptor >= Pointer( header + 48 ) && descriptor < Pointer( header + 20 ) );
		return Word( descriptor + 8 );
	}

	internal (Vector3 Position, float Heading) PlayerStart()
	{
		var human = ReadGroups().Find( group => group.Type == 0x48756d6e );
		Require( human.Count == 1 && human.Stride > 112 );
		int player = objectOrigin + human.Offset;
		var point = Position( player + 76, true );
		Require( point == Position( player + 4, true ) );
		float angle = BitConverter.Int32BitsToSingle( Big( player + 16 ) );
		Require( float.IsFinite( angle ) );
		return (point, angle);
	}

	internal void ReadFaces( int index, Action<Face> visit ) =>
		ReadPolygons( index, (a,b,c,d,n,param) => visit( new Face( a.Position, b.Position, c.Position, d.Position, n, param ) ) );

	internal void ReadPolygons( int index, Polygon visit )
	{
		int r = Record( index );
		int p = Pointer( r + 40 );
		var low = new Vector3( float.MaxValue );
		var high = new Vector3( float.MinValue );
		int vertices = 0, count = 0;
		for ( ; ; p += 20 )
		{
			Slice( p, 20 );
			int command = Word( p );
			if ( command == 3 )
			{
				Require( count > 0 && low == Position( r ) && high == Position( r + 12 ) );
				return;
			}
			if ( command == 4 )
			{
				vertices = Pointer( p + 4 );
				count = Word( p + 8 );
				Require( count is > 0 and <= 16 );
				Slice( vertices, count * 40 );
				for ( int i = 0; i < count; i++ )
				{
					var point = Position( vertices + 40 * i );
					low = Vector3.Min( low, point );
					high = Vector3.Max( high, point );
				}
				continue;
			}
			if ( command == 5 ) continue; // No face indices. Its runtime role is unresolved.
			Require( command is 6 or 7 );
			SurfacePoint Corner( int slot )
			{
				int id = Word( p + slot * 4 );
				Require( (uint)id < count );
				int offset = vertices + 40 * id;
				float u = BitConverter.Int32BitsToSingle( Word( offset + 16 ) );
				float v = BitConverter.Int32BitsToSingle( Word( offset + 20 ) );
				Require( float.IsFinite( u ) && float.IsFinite( v ) );
				var color = new Color32( (byte)Word( offset + 24 ), (byte)Word( offset + 28 ),
					(byte)Word( offset + 32 ), (byte)Word( offset + 36 ) );
				return new SurfacePoint( Position( offset ), new Vector2( u, v ), color );
			}
			visit( Corner( 1 ), Corner( 2 ), Corner( 3 ),
				command == 6 ? Corner( 4 ) : default, command == 6 ? 4 : 3, command == 7 ? Word( p + 16 ) : 0 );
		}
	}

	// Independent packed polygon representation, only for single-triangle records.
	internal Face Triangle( int index )
	{
		int r = Record( index );
		Require( Word( r + 24 ) == 0x30001 );
		int indices = Pointer( r + 32 );
		int positions = Pointer( header + 68 );
		Vector3 Point( int i ) => Position( positions + 12 * BinaryPrimitives.ReadUInt16LittleEndian( Slice( indices + 2 * i, 2 ) ) );
		return new Face( Point( 0 ), Point( 1 ), Point( 2 ), default, 3, 0 );
	}

	// Variants 4 and 7 have a big-endian relative address space inside the little-endian image.
	// Keep tag values intact. A resolved link is not necessarily a gameplay trigger.
	internal sealed class Region
	{
		internal int Address { get; init; }
		internal int Id { get; init; }
		internal Vector3 Point { get; init; }
		internal int[] Links { get; set; }
		internal int[] Tags { get; init; }
		internal int[] Values { get; init; }
		internal int Value( int tag )
		{
			int slot = Array.IndexOf( Tags, tag );
			Require( slot >= 0 );
			return Values[slot];
		}
	}

	int RegionOrigin()
	{
		int length = Big( Block );
		Require( length > 0 && length < BlockEnd - Block );
		int origin = objectOrigin;
		Require( BlockEnd - origin - length is 20 or 24 );
		Require( origin > Block && Big( origin - 4 ) == 0xffc && Big( origin ) is 4 or 7 );
		return origin;
	}

	internal Region[] ReadRegions()
	{
		int origin = RegionOrigin();
		int length = Big( Block );
		ReadOnlySpan<byte> signature = Big( origin ) == 4 ? "\u0001\u0003\u0009\u001b"u8 : "\u001c\u0005\u0002\u0009"u8;
		int start = Big( origin + 12 );
		Require( start >= 16 && start < length && start % 4 == 0 );
		int firstId = Big( origin + start - 4 );
		Require( firstId is >= 0 and <= 255 && firstId < (length - start) / 52 );
		var result = new Region[firstId + 1];
		var offsets = new int[result.Length];
		int cursor = origin + start;
		for ( int id = firstId; id >= 0; id-- )
		{
			while ( cursor <= origin + length - 52 && (Big( cursor - 4 ) != id ||
				Slice( cursor + 20, 7 ).IndexOf( signature ) < 0 ) )
				cursor += 4;

			Require( cursor <= origin + length - 52 && (id != firstId || cursor == origin + start) );
			offsets[firstId - id] = cursor - origin;
			var tags = Slice( cursor + 20, 32 );
			int n = tags.IndexOf( (byte)0 );
			Require( n > 0 && cursor + 52 + n * 4 <= origin + length );
			Require( tags[..n].IndexOf( signature ) >= 0 );
			var region = new Region { Id = id, Address = cursor, Point = Position( cursor, true ), Tags = new int[n], Values = new int[n] };
			for ( int j = 0; j < n; j++ )
			{
				region.Tags[j] = tags[j];
				region.Values[j] = Big( cursor + 52 + j * 4 );
			}
			result[id] = region;
			cursor += 52 + n * 4;
		}

		foreach ( var region in result )
		{
			// 49E380 and 49F08B start at the word preceding the payload
			// for both layouts. Version 7 can start with another region.
			int link = region.Value( 7 ) - 4;
			if ( Big( origin ) == 4 ) Require( Big( origin + link ) == offsets[firstId - region.Id] );
			Require( link >= start && link < length && link % 4 == 0 );
			int count = 0;
			while ( link + 4 * count < length && Big( origin + link + 4 * count ) != 0 )
				Require( ++count <= result.Length );
			Require( link + 4 * count < length );
			region.Links = new int[count];
			for ( int j = 0; j < count; j++ )
			{
				int target = Array.BinarySearch( offsets, Big( origin + link + 4 * j ) );
				Require( target >= 0 );
				region.Links[j] = firstId - target;
			}
		}
		return result;
	}

	internal int[] GeometryFor( Region region, int tag )
	{
		Require( tag is 1 or 3 or 9 or 18 );
		int value = region.Value( tag );
		Require( value >> 24 == 5 );
		int first = Pointer( header + 36 );
		int slot = value & 0xffffff;
		Require( slot < (Pointer( header + 32 ) - first) / 24 );
		int node = first + 24 * slot;
		int n = Word( node + 12 );
		Require( n >= 0 && n <= Count );
		if ( n == 0 ) return Array.Empty<int>();
		int list = Pointer( node + 16 );
		var indices = new int[n];
		for ( int j = 0; j < n; j++ )
		{
			int delta = Pointer( list + 4 * j ) - geometry;
			Require( delta >= 0 && delta % 44 == 0 && delta / 44 < Count );
			indices[j] = delta / 44;
		}
		return indices;
	}

	// The relative pointers address payloads, after the four-byte type marker.
	internal readonly record struct ObjectGroup( int Type, int Offset, int Count, int Stride );
	internal readonly record struct ScriptAction( int Owner, int Slot, int Offset, int Target, int Opcode, int Operand, int Next,
		ObjectId Binding, ObjectId Linked );
	const int Dfob = 0x44666f62;
	internal readonly record struct ObjectId( int Type, int Index );

	static ObjectId Resolve( List<ObjectGroup> groups, int offset )
	{
		if ( offset == 0 ) return default;
		foreach ( var group in groups )
		{
			if ( offset < group.Offset || offset >= group.Offset + group.Count * group.Stride ) continue;
			int delta = offset - group.Offset;
			Require( delta % group.Stride == 0 );
			if ( group.Type == Dfob ) Require( group.Stride == 164 );
			return new ObjectId( group.Type, delta / group.Stride );
		}
		throw new InvalidDataException( "Invalid PC object reference" );
	}

	// Dfob may be parked below the level while Trop retains its own position.
	// Keep both, as well as the independent model translation.
	internal readonly record struct Troop( int Index, int Offset, int ObjectIndex, Vector3 ObjectPosition, ModelRoot Root, int PoseNode, int DeathRelay = -1 );

	// 4A024A bypasses the class-zero hurt cue when flag 0x10 is set.
	// Runtime Trop +74, serialized +70. 4A024D checks the high flag.
	internal static bool SuppressesHurt( int flags ) => (flags & 0x01000000) != 0;
	internal bool SilentHurt( Troop actor ) => SuppressesHurt( Big( objectOrigin + actor.Offset + 112 ) );

	internal IEnumerable<Troop> ReadTroops()
	{
		var groups = ReadGroups();
		var actors = groups.Find( x => x.Type == 0x54726f70 );
		Require( actors.Stride == 288 );
		for ( int i = 0; i < actors.Count; i++ )
		{
			int offset = actors.Offset + actors.Stride * i;
			int t = objectOrigin + offset;
			int link = Big( t + 108 );
			var obj = Resolve( groups, link );
			Require( obj.Type == Dfob );
			int q = objectOrigin + link;
			Require( Big( q + 148 ) == offset && Big( q + 128 ) == Big( t + 280 ) );
			var position = Position( t + 76, true );
			Require( position == Position( t + 4, true ) );
			var root = ReadRoot( Big( t + 280 ), position );
			int pose = ReadRoot( Big( t + 164 ), position ).Node;
			// PC 49FC22 follows Trop -> Dfob -> Mort receiver. Other levels
			// may target a different object class, never treat it as Info.
			var receiver = Resolve( groups, Big( q + 152 ) );
			yield return new Troop( i, offset, obj.Index, Position( q + 76, true ), root, pose,
				receiver.Type == 0x496e666f ? receiver.Index : -1 );
		}
	}

	int FindObjectOrigin()
	{
		int origin = Block + 4;
		while ( origin < BlockEnd && Big( origin - 4 ) != 0xffc ) origin += 4;
		Require( origin < BlockEnd );
		return origin;
	}

	internal List<ObjectGroup> ReadGroups()
	{
		int origin = objectOrigin;
		var groups = new List<ObjectGroup>();
		for ( int p = origin; p <= BlockEnd - 44; p += 4 )
		{
			int offset = p + 44 - origin;
			if ( Big( p + 16 ) != offset ) continue;
			int type = Big( p );
			int n = Big( p + 8 );
			int stride = Big( p + 12 );
			if ( type == 0 || type != Big( p + 40 ) ) continue;
			Require( n > 0 );
			Require( stride >= 4 && stride % 4 == 0 && n <= (BlockEnd - p - 40) / stride );
			for ( int j = 0; j < n; j++ )
				Require( Big( p + 40 + j * stride ) == type );
			groups.Add( new ObjectGroup( type, offset, n, stride ) );
			p += 36 + n * stride;
		}
		Require( groups.Count > 0 );
		return groups;
	}

	internal List<ScriptAction> ReadActions()
	{
		int origin = RegionOrigin();
		Require( Big( origin ) == 7 );
		var groups = ReadGroups();
		var info = groups.Find( x => x.Type == 0x496e666f ); // Info
		var next = groups.Find( x => x.Type == 0x4d69736c ); // Misl
		Require( info.Stride == 392 && next.Count > 0 );
		int first = info.Offset + info.Count * info.Stride;
		int size = next.Offset - 40 - first;
		Require( size > 0 && size % 16 == 0 );
		var seen = new bool[size / 16];
		var actions = new List<ScriptAction>( seen.Length );
		for ( int owner = 0; owner < info.Count; owner++ )
		{
			int record = origin + info.Offset + owner * info.Stride;
			for ( int slot = 0; slot < 7; slot++ )
			{
				int offset = Big( record + 188 + 12 * slot );
				while ( offset != 0 )
				{
					Require( offset >= first && offset < first + size && (offset - first) % 16 == 0 );
					int index = (offset - first) / 16;
					Require( !seen[index] );
					seen[index] = true;
					int p = origin + offset;
					int target = Big( p - 4 );
					var binding = Resolve( groups, target );
					var linked = binding.Type == Dfob ? Resolve( groups, Big( origin + target + 148 ) ) : default;
					actions.Add( new ScriptAction( owner, slot, offset, target, Big( p ), Big( p + 4 ), Big( p + 8 ), binding, linked ) );
					offset = Big( p + 8 );
				}
			}
		}
		Require( actions.Count == seen.Length );
		return actions;
	}

	// These offsets belong to individual PC object types. Placement and model
	// translation can differ even when they reference the same actor.
	internal readonly record struct ModelRoot( int Node, Vector3 Placement, Vector3 Translation );

	// Echo Gun! 0x409. The shared tripod bank owns the frame and barrel.
	internal IEnumerable<(Vector3 Position, float Yaw, float Delay, int Index, bool Retracting)> TripodPlacements()
	{
		var groups = ReadGroups();
		var group = groups.Find( g => g.Type == 0x47756e21 );
		if ( group.Count == 0 ) yield break;
		Require( group.Stride == 292 );
		for ( int i = 0; i < group.Count; ++i )
		{
			int offset = group.Offset + group.Stride * i;
			int p = objectOrigin + offset;
			float Value( int j ) => BitConverter.Int32BitsToSingle( Big( p + j ) );
			int obj = Big( p + 108 );
			Require( Resolve( groups, obj ).Type == Dfob && Big( objectOrigin + obj + 148 ) == offset );
			// Gall A slots 8/9 retain coordinates in Gun! but their Dfobs
			// are parked below the map with the 0x1000 exclusion bit.
			if ( (Big( p ) & 0x1000) != 0 && Position( objectOrigin + obj + 76, true ).z == -2000 ) continue;
			Require( (Big( p ) & 65535) == 0x43 && Big( p + 112 ) is 0x409 or 0x42d &&
				Big( p + 120 ) == 3 && Big( p + 124 ) == 100 && Value( 128 ) >= 0 &&
				Value( 160 ) == 100 && Value( 164 ) == 100 && Value( 20 ) == 0 && Value( 24 ) == 0 );
			var position = Position( p + 76, true );
			Require( position == Position( objectOrigin + obj + 76, true ) && position.z != -2000 );
			yield return (position, Value( 16 ), Value( 128 ), i, Big( p + 112 ) == 0x42d);
		}
	}

	internal ModelRoot ReadModelRoot( ObjectGroup group, int index )
	{
		Require( (uint)index < group.Count );
		int slot = group.Type switch
		{
			0x53706472 or 0x41544154 => 172, // Spdr, ATAT
			0x41545354 => 236, // ATST
			0x53746674 => 176, // Stft
			0x54696546 => 144, // TieF
			0x42696b65 => 244, // Bike
			_ => throw new InvalidDataException( "Unknown model binding" )
		};
		int p = objectOrigin + group.Offset + group.Stride * index;
		Require( group.Stride >= slot + 8 && Big( p - 4 ) == group.Type );
		int reference = Big( p + slot );
		return ReadRoot( reference, Position( p + 76, true ) );
	}

	// Echo A's unlinked Dfob props have a yaw-only placement followed by
	// one shared identity transform and a direct mesh list.
	internal IEnumerable<(ModelRoot Root, int SharedNode, float Yaw)> HangarProps()
	{
		var group = ReadGroups().Find( x => x.Type == Dfob );
		Require( group.Stride == 164 );
		for ( int i = 0; i < group.Count; ++i )
		{
			int q = objectOrigin + group.Offset + group.Stride * i;
			if ( Big( q + 100 ) != 0x20000 || Big( q + 148 ) != 0 || Big( q + 128 ) >> 24 != 1 ) continue;
			var root = ReadRoot( Big( q + 128 ), Position( q + 76, true ) );
			int p = root.Node;
			Require( (root.Placement - root.Translation).Length < 0.00005f && Word( p + 12 ) == 1 );
			for ( int j = 0; j < 3; j++ )
				Require( (Position( p + 20 + 12 * j ) - Position( q + 28 + 16 * j, true )).Length < 0.000001f );
			var x = Position( p + 20 );
			Require( x.z == 0 && MathF.Abs( x.Length - 1 ) < 0.00001f );
			Require( Position( p + 32 ) == new Vector3( -x.y, x.x, 0 ) && Position( p + 44 ) == Vector3.Up );
			int shared = Pointer( Pointer( p + 16 ) );
			Require( (Word( shared ) & 65535) == 0xd064 && Word( shared + 12 ) == 1 );
			Require( Position( shared + 20 ) == Vector3.Forward && Position( shared + 32 ) == Vector3.Left &&
				Position( shared + 44 ) == Vector3.Up && Position( shared + 56 ) == Vector3.Zero );
			int list = Pointer( Pointer( shared + 16 ) );
			Require( (Word( list ) & 65535) == 0x3064 );
			yield return (root, shared, MathF.Atan2( x.y, x.x ) * 180 / MathF.PI);
		}
	}

	// 49CD70 calls 4085F0 before play. The signed control at runtime +94
	// selects difficulty. An enabled parked Dfob recovers its +64 owner.
	internal const int PickupDifficulty = 3;
	internal static bool PickupActive( int control, int difficulty ) => difficulty switch
	{
		1 => control is not (2 or 3),
		2 => control is not (-1 or 3),
		3 => control is not (-1 or -2),
		_ => true
	};

	internal (int Shared, float Heading) MenuItem( int index, int kind, int amount )
	{
		var group = ReadGroups().Find( g => g.Type == Dfob );
		Require( (uint)index < group.Count && group.Stride == 164 );
		int p = objectOrigin + group.Offset + group.Stride * index;
		Require( Big( p + 132 ) == kind && BitConverter.Int32BitsToSingle( Big( p + 136 ) ) == amount &&
			Big( p + 148 ) == 0 && Big( p + 152 ) == 0 && (Big( p + 100 ) & 1) != 0 );
		var root = ReadRoot( Big( p + 128 ), default );
		Require( Word( root.Node + 12 ) == 1 );
		return (Pointer( Pointer( root.Node + 16 ) ), Position( p + 116, true ).x);
	}

	internal IEnumerable<(int Index, ModelRoot Root, int Shared, float Yaw)> Details()
	{
		var group = ReadGroups().Find( g => g.Type == Dfob );
		for ( int i = 0; i < group.Count; i++ )
		{
			int p = objectOrigin + group.Offset + group.Stride * i;
			if ( (Big( p + 100 ) & 1) == 0 || Big( p + 132 ) <= 1 || Big( p + 148 ) != 0 ||
				Big( p + 128 ) >> 24 != 1 || !PickupActive( Big( p + 144 ), PickupDifficulty ) ) continue;
			bool parked = Big( p + 92 ) == 0;
			if ( parked && Big( p + 96 ) == 0 ) continue;
			var position = Position( p + 104, true );
			var root = ReadRoot( Big( p + 128 ), position );
			int r = root.Node;
			var angles = Position( p + 116, true );
			Require( angles.y == 0 && angles.z == 0 && Word( r + 12 ) == 1 );
			if ( !parked )
			{
				// DATA08 stores the initial render transform relative to its camera.
				var origin = Big( objectOrigin ) == 4 ? new Vector3( 500, 400, 2 ) : Vector3.Zero;
				var x = Position( r + 20 );
				Require( position == Position( p + 76, true ) && (root.Translation - position - origin).Length < 0.0001f &&
					x.z == 0 && MathF.Abs( x.Length - 1 ) < 0.00001f &&
					Position( r + 32 ) == new Vector3( -x.y, x.x, 0 ) && Position( r + 44 ) == Vector3.Up );
			}
			yield return (i, root, Pointer( Pointer( r + 16 ) ), angles.x);
		}
	}
	internal List<Part> DetailParts( int shared )
	{
		var result = new List<Part>();
		void Visit( int p, Basis matrix, int depth )
		{
			Require( depth < 16 );
			var (table, count) = NodeInfo( p );
			Require( table is 20 or 24 or 28 or 36 );
			if ( table is 20 or 24 )
				matrix = matrix.Compose( new Basis( Position( p + 20 ), Position( p + 32 ),
					Position( p + 44 ), Position( p + 56 ) ) );
			for ( int i = 0; i < count; i++ )
			{
				int child = Pointer( Pointer( p + 16 ) + i * 4 );
				if ( table != 36 ) Visit( child, matrix, depth + 1 );
				else
				{
					int record = (child - geometry) / 44;
					Require( Record( record ) == child );
					result.Add( new Part( record, matrix ) );
				}
			}
		}
		Visit( shared, Basis.Identity, 0 );
		return result;
	}

	internal ModelRoot TrainRoot( Region region )
	{
		Require( Big( RegionOrigin() ) == 4 );
		return ReadRoot( region.Value( 27 ), region.Point );
	}

	ModelRoot ReadRoot( int reference, Vector3 placement )
	{
		int local = reference & 0xffffff;
		int first = Pointer( header + 20 );
		Require( reference >> 24 == 1 && local < (Pointer( header + 24 ) - first) / 72 );
		int root = first + 72 * local;
		Require( (Word( root ) & 0xffff) == 0xd065 );
		return new ModelRoot( root, placement, Position( root + 56 ) );
	}

	(int Table, int Count) NodeInfo( int p )
	{
		(int table, int next, int stride) = (Word( p ) & 0xffff) switch
		{
			0xd065 => (20, 24, 72),
			0xd064 => (24, 28, 72),
			0x5064 => (28, 36, 20),
			0x3064 => (36, 32, 24),
			0x5065 => (32, 40, 24),
			_ => throw new InvalidDataException( "Unknown scene node" )
		};
		int first = Pointer( header + table );
		Require( p >= first && p + stride <= Pointer( header + next ) && (p - first) % stride == 0 );
		int n = Word( p + 12 );
		Require( n >= 0 && n <= Count );
		return (table, n);
	}

	internal readonly record struct Basis( Vector3 X, Vector3 Y, Vector3 Z, Vector3 Origin )
	{
		internal static Basis Identity => new( Vector3.Forward, Vector3.Left, Vector3.Up, Vector3.Zero );
		Vector3 Direction( Vector3 v ) => X * v.x + Y * v.y + Z * v.z;
		internal Vector3 Apply( Vector3 v ) => Origin + Direction( v );
		internal Basis Compose( Basis child ) => new( Direction( child.X ), Direction( child.Y ),
			Direction( child.Z ), Apply( child.Origin ) );
	}

	internal readonly record struct Part( int Record, Basis Matrix )
	{
		internal int Joint { get; init; }
	}

	internal readonly record struct ActorPose( List<Part> Parts, int? StoredDetail );

	// Echo snowtroopers use branch zero at every distance in Sandbox. Keep
	// the PC selection for diagnostics. Neither branch controls spawning.
	internal ActorPose ReadPose( Troop actor ) => WalkPose( actor, null );

	ActorPose WalkPose( Troop actor, Action<int,int,Basis> visitJoint, int? expectedSelectors = null )
	{
		var parts = new List<Part>();
		var path = new HashSet<int>();
		int remaining = geometry / 20;
		bool foundPose = false;
		int? detail = null;
		int selectors = 0;
		void Visit( int p, Basis parent, int joint )
		{
			Require( --remaining >= 0 && path.Count < 64 && path.Add( p ) );
			var (table, count) = NodeInfo( p );
			foundPose |= p == actor.PoseNode;
			if ( table is 20 or 24 )
			{
				var local = new Basis( Position( p + 20 ), Position( p + 32 ), Position( p + 44 ), Position( p + 56 ) );
				parent = parent.Compose( local );
				if ( table == 20 && p != actor.Root.Node )
				{
					int next = (p - actor.PoseNode) / 72;
					visitJoint?.Invoke( next, joint, local );
					joint = next;
				}
			}
			if ( table == 32 )
			{
				int saved = Word( p + 20 );
				Require( count == 2 && saved is >= -1 and <= 1 && (detail == null || detail == saved) );
				detail = saved;
				selectors++;
				count = 1;
			}
			int list = count > 0 ? Pointer( p + 16 ) : 0;
			for ( int j = 0; j < count; ++j )
			{
				int child = Pointer( list + 4 * j );
				Require( (table == 36) == (child >= geometry) );
				if ( table == 36 )
				{
					int id = (child - geometry) / 44;
					Require( Record( id ) == child && parts.Count < Count );
					parts.Add( new Part( id, parent ) { Joint = joint } );
				}
				else Visit( child, parent, joint );
			}
			path.Remove( p );
		}
		Visit( actor.Root.Node, Basis.Identity, -1 );
		Require( foundPose && parts.Count > 0 && (expectedSelectors.HasValue
			? selectors == expectedSelectors.Value : selectors is 0 or 15 or 16) );
		return new ActorPose( parts, detail );
	}

	// Collect unique dependencies, not draw instances. Shared children can be
	// referenced by several branches with different transforms.
	internal HashSet<int> ModelGeometry( ModelRoot root )
	{
		var visited = new HashSet<int>();
		var pending = new Stack<int>();
		var records = new HashSet<int>();
		pending.Push( root.Node );
		while ( pending.TryPop( out int p ) )
		{
			if ( !visited.Add( p ) ) continue;
			if ( p >= geometry )
			{
				int index = (p - geometry) / 44;
				Require( Record( index ) == p );
				records.Add( index );
				continue;
			}

			var (table, n) = NodeInfo( p );
			if ( n == 0 ) continue;
			int children = Pointer( p + 16 );
			for ( int j = 0; j < n; j++ )
			{
				int child = Pointer( children + 4 * j );
				Require( (table == 36) == (child >= geometry) );
				pending.Push( child );
			}
		}
		return records;
	}
}
