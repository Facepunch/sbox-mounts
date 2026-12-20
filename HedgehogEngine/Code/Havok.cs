using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Affine = System.Numerics.Matrix4x4;

namespace HedgehogEngine;

/// <summary>
/// A Havok file's objects. Sonic Generations ships Havok 2010 packfiles and its remaster Havok 2022 tagfiles of the
/// same classes, laid out differently, so members are found by name: <see cref="Field"/> takes "class.member", through
/// nested structs ("hkpRigidBody.collidable.shape"), and gives the member's offset inside an object of that class.
/// </summary>
abstract class HavokFile
{
	protected byte[] data;
	protected int start; // of the data every offset here is relative to

	public readonly List<(int Offset, string Type)> Objects = new();

	public static HavokFile Open( byte[] file ) => Tagfile.Is( file ) ? new Tagfile( file ) : new Packfile( file );

	/// <summary>The class of the object at <paramref name="offset"/>.</summary>
	public abstract string Type( int offset );
	public abstract int Field( string path );
	public abstract int Size( string type );
	public abstract int PointerSize { get; }

	/// <summary>Where the pointer stored at <paramref name="at"/> leads, or -1.</summary>
	public abstract int Pointer( int at );

	/// <summary>The hkArray stored at <paramref name="at"/>.</summary>
	public abstract (int Data, int Count) Array( int at );

	public int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + at ) );
	public float F32( int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( start + at ) );
	public byte U8( int at ) => data[start + at];
	public ushort U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( start + at ) );
	public short I16( int at ) => BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( start + at ) );
	public string Str( int at ) => at < 0 ? null : Encoding.ASCII.GetString( data, start + at, System.Array.IndexOf( data, (byte)0, start + at ) - start - at );
	public System.Numerics.Vector3 Vector( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );
	public System.Numerics.Quaternion Quaternion( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ), F32( at + 12 ) );

	// hkTransform: three rotation columns then the translation, as a row-vector matrix.
	public Affine Transform( int at )
	{
		var x = Vector( at ); var y = Vector( at + 16 ); var z = Vector( at + 32 ); var t = Vector( at + 48 );
		return new Affine( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, t.X, t.Y, t.Z, 1 );
	}

	// hkQsTransform: translation, rotation, scale, each 16 bytes.
	public Affine QsTransform( int at ) =>
		Affine.CreateScale( Vector( at + 32 ) ) * Affine.CreateFromQuaternion( Quaternion( at + 16 ) ) * Affine.CreateTranslation( Vector( at ) );
}

/// <summary>
/// Havok binary packfile: section headers, then the data section's pointer fixups (local and global) and its
/// virtual fixups, which give every object's offset and class name.
/// </summary>
sealed class Packfile : HavokFile
{
	readonly Dictionary<int, int> pointers = new();
	readonly Dictionary<int, string> types = new();

	public Packfile( byte[] file )
	{
		data = file;
		if ( BinaryPrimitives.ReadUInt32LittleEndian( file ) != 0x57E0E057 || file[16] != 4 || file[17] != 1 )
			throw new InvalidDataException( "Not a 32-bit little-endian Havok packfile." );

		int Section( string name ) // { char name[20], i32 start, local, global, virtual, exports, imports, end }
		{
			for ( int i = 0; i < BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( 20 ) ); i++ )
				if ( Encoding.ASCII.GetString( file, 64 + i * 48, name.Length ) == name ) return 64 + i * 48;
			throw new InvalidDataException( $"Havok packfile has no {name} section." );
		}
		int Header( int section, int index ) => BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( section + 20 + index * 4 ) );

		int classnames = Header( Section( "__classnames__" ), 0 );
		int section = Section( "__data__" );
		start = Header( section, 0 );
		int local = start + Header( section, 1 ), global = start + Header( section, 2 ), virt = start + Header( section, 3 ), end = start + Header( section, 4 );

		for ( int p = local; p + 8 <= global; p += 8 )
			if ( I32( p - start ) != -1 ) pointers[I32( p - start )] = I32( p - start + 4 );
		for ( int p = global; p + 12 <= virt; p += 12 )
			if ( I32( p - start ) != -1 ) pointers[I32( p - start )] = I32( p - start + 8 );
		for ( int p = virt; p + 12 <= end; p += 12 )
		{
			int offset = I32( p - start );
			if ( offset == -1 ) continue;
			int name = classnames + I32( p - start + 8 );
			types[offset] = Encoding.ASCII.GetString( file, name, System.Array.IndexOf( file, (byte)0, name ) - name );
			Objects.Add( (offset, types[offset]) );
		}
	}

	public override string Type( int offset ) => types.GetValueOrDefault( offset, "null" );
	public override int PointerSize => 4;
	public override int Pointer( int at ) => pointers.TryGetValue( at, out var target ) ? target : -1;
	public override (int Data, int Count) Array( int at ) => (Pointer( at ), I32( at + 4 )); // { T* data, i32 size, i32 capacityAndFlags }

	// Havok 2010's 32-bit layouts, from the reflection tables in SonicGenerations.exe.
	// A switch, not a static dictionary: hotload keeps static values, so a table would miss edits until a restart.
	public override int Field( string path ) => path switch
	{
		"hkaSkeleton.name" => 8,
		"hkaSkeleton.bones" => 24,
		"hkaBone.name" => 0,
		"hkaAnimationBinding.originalSkeletonName" => 8,
		"hkaAnimationBinding.animation" => 12,
		"hkaAnimationBinding.transformTrackToBoneIndices" => 16,
		"hkaAnimation.duration" => 12,
		"hkaAnimation.numberOfTransformTracks" => 16,
		"hkaSplineCompressedAnimation.numFrames" => 40,
		"hkaSplineCompressedAnimation.numBlocks" => 44,
		"hkaSplineCompressedAnimation.maxFramesPerBlock" => 48,
		"hkaSplineCompressedAnimation.maskAndQuantizationSize" => 52,
		"hkaSplineCompressedAnimation.frameDuration" => 64,
		"hkaSplineCompressedAnimation.blockOffsets" => 68,
		"hkaSplineCompressedAnimation.data" => 116,
		"hkaInterleavedUncompressedAnimation.transforms" => 40,
		"hkpRigidBody.collidable.shape" => 16,
		"hkpRigidBody.motion.motionState.transform" => 240,
		"hkpMoppBvTreeShape.child.childShape" => 52,
		"hkpListShape.childInfo" => 24,
		"hkpListShape::ChildInfo.shape" => 0,
		"hkpConvexTranslateShape.childShape.childShape" or "hkpConvexTransformShape.childShape.childShape" => 24,
		"hkpConvexTranslateShape.translation" or "hkpConvexTransformShape.transform" => 32,
		"hkpConvexVerticesShape.rotatedVertices" => 64,
		"hkpConvexVerticesShape.numVertices" => 76,
		"hkpBoxShape.halfExtents" => 32,
		"hkpSphereShape.radius" or "hkpCapsuleShape.radius" or "hkpCylinderShape.radius" => 16,
		"hkpCylinderShape.cylRadius" => 20,
		"hkpCapsuleShape.vertexA" or "hkpCylinderShape.vertexA" => 32,
		"hkpCapsuleShape.vertexB" or "hkpCylinderShape.vertexB" => 48,
		"hkpCylinderShape.perpendicular1" => 64,
		"hkpCylinderShape.perpendicular2" => 80,
		"hkpStorageExtendedMeshShape.trianglesSubparts" => 184,
		"hkpStorageExtendedMeshShape.shapesSubparts" => 196,
		"hkpStorageExtendedMeshShape.meshstorage" => 240,
		"hkpExtendedMeshShape::TrianglesSubpart.transform" => 64,
		"hkpStorageExtendedMeshShape::MeshSubpartStorage.vertices" => 8,
		"hkpStorageExtendedMeshShape::MeshSubpartStorage.indices16" => 32,
		"hkpStorageExtendedMeshShape::MeshSubpartStorage.indices32" => 44,
		"hkpExtendedMeshShape::ShapesSubpart.childShapes" => 20,
		"hkpExtendedMeshShape::ShapesSubpart.rotation" => 32,
		"hkpExtendedMeshShape::ShapesSubpart.translation" => 48,
		_ => throw new NotSupportedException( $"Havok 2010's {path} isn't known." ),
	};

	public override int Size( string type ) => type switch
	{
		"hkaBone" => 8,
		"hkpListShape::ChildInfo" => 16,
		"hkpExtendedMeshShape::TrianglesSubpart" => 112,
		"hkpExtendedMeshShape::ShapesSubpart" => 64,
		_ => throw new NotSupportedException( $"Havok 2010's {type} isn't known." ),
	};
}

/// <summary>
/// Havok tagfile: nested chunks of { u32 size (big-endian, flags in its top two bits, 0x40000000 for a leaf), char
/// tag[4] }. DATA holds the objects; TYPE describes their classes (TST1 class names and TNA1 naming each class, FST1
/// member names and TBDY laying each class out), with numbers packed into as few bytes as they need; INDX's ITEM lists what the
/// data is made of as { u32 class | kind &lt;&lt; 28, u32 offset, u32 count }, kind 1 an object and 2 an array. A pointer
/// in the data is the number of the item it leads to.
/// </summary>
sealed class Tagfile : HavokFile
{
	sealed class Class
	{
		public string Name;
		public int Parent, Size;
		public readonly List<(string Name, int Offset, int Type)> Members = new();
	}

	readonly Class[] classes;
	readonly (int Offset, int Count)[] items;
	readonly Dictionary<int, string> types = new();
	readonly Dictionary<string, int> fields = new();

	public static bool Is( byte[] file ) => file.Length >= 8 && file.AsSpan( 4, 4 ).SequenceEqual( "TAG0"u8 );

	public Tagfile( byte[] file )
	{
		data = file;
		var chunks = new Dictionary<string, (int Start, int End)>();
		void Read( int at, int end )
		{
			while ( at + 8 <= end )
			{
				uint head = BinaryPrimitives.ReadUInt32BigEndian( file.AsSpan( at ) );
				int size = (int)(head & 0x3FFFFFFF);
				if ( size < 8 || at + size > end ) break;
				chunks[Encoding.ASCII.GetString( file, at + 4, 4 )] = (at + 8, at + size);
				if ( (head & 0x40000000) == 0 ) Read( at + 8, at + size );
				at += size;
			}
		}
		Read( 0, file.Length );
		(int Start, int End) Chunk( string tag ) => chunks.TryGetValue( tag, out var c ) ? c : throw new InvalidDataException( $"Havok tagfile has no {tag} chunk." );
		string[] Strings( string tag ) => Encoding.ASCII.GetString( file, Chunk( tag ).Start, Chunk( tag ).End - Chunk( tag ).Start ).Split( '\0' );

		start = Chunk( "DATA" ).Start;
		int p = 0;
		int Packed() // its first byte's leading ones count the bytes that follow
		{
			int b = file[p++];
			var (mask, more) = b < 0x80 ? (0x7F, 0) : b < 0xC0 ? (0x3F, 1) : b < 0xE0 ? (0x1F, 2) : b < 0xE8 ? (0x07, 3)
				: throw new InvalidDataException( "Havok tagfile holds a number too large to read." );
			int value = b & mask;
			while ( more-- > 0 ) value = value << 8 | file[p++];
			return value;
		}

		// TNA1: the class count, then per class { name, template count, { name, value }[] }.
		var names = Strings( "TST1" );
		p = Chunk( "TNA1" ).Start;
		classes = new Class[Packed()];
		for ( int i = 1; i < classes.Length; i++ )
		{
			classes[i] = new Class { Name = names[Packed()] };
			for ( int templates = Packed(); templates > 0; templates-- ) { Packed(); Packed(); }
		}

		// TBDY: per class { class, parent, what follows }: 1 a format, 2 the class it points at or holds, 4 a version,
		// 8 size and alignment, 16 flags, 32 members ({ name, flags, [something when flags has 0x80,] offset, class }),
		// 64 interfaces, 128 an attribute.
		var members = Strings( "FST1" );
		for ( (p, int end) = Chunk( "TBDY" ); p < end; )
		{
			int index = Packed();
			if ( index == 0 ) break;
			var c = classes[index];
			c.Parent = Packed();
			int has = Packed();
			if ( (has & 1) != 0 ) Packed();
			if ( (has & 2) != 0 ) Packed();
			if ( (has & 4) != 0 ) Packed();
			if ( (has & 8) != 0 ) { c.Size = Packed(); Packed(); }
			if ( (has & 16) != 0 ) Packed();
			if ( (has & 32) != 0 )
			{
				for ( int count = Packed() & 0xFFFF; count > 0; count-- )
				{
					var name = members[Packed()];
					if ( (Packed() & 0x80) != 0 ) Packed();
					int offset = Packed();
					c.Members.Add( (name, offset, Packed()) );
				}
			}
			if ( (has & 64) != 0 )
				for ( int count = Packed(); count > 0; count-- ) { Packed(); Packed(); }
			if ( (has & 128) != 0 ) Packed();
		}

		var (item, last) = Chunk( "ITEM" );
		items = new (int, int)[(last - item) / 12];
		for ( int i = 0; i < items.Length; i++, item += 12 )
		{
			uint type = BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( item ) );
			int offset = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( item + 4 ) );
			items[i] = (offset, BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( item + 8 ) ));
			if ( type >> 28 != 1 || !types.TryAdd( offset, classes[type & 0xFFFFFF].Name ) ) continue;
			Objects.Add( (offset, types[offset]) );
		}
	}

	public override string Type( int offset ) => types.GetValueOrDefault( offset, "null" );
	public override int PointerSize => 8;

	(int Offset, int Count) Item( int at )
	{
		ulong index = BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( start + at ) );
		return index == 0 || index >= (ulong)items.Length ? (-1, 0) : items[index];
	}

	public override int Pointer( int at ) => Item( at ).Offset;

	// An array's size is its item's: the hkArray's own size member isn't always written.
	public override (int Data, int Count) Array( int at ) => Item( at );

	int Find( string type )
	{
		for ( int i = 1; i < classes.Length; i++ )
			if ( classes[i].Name == type ) return i;
		throw new InvalidDataException( $"Havok tagfile doesn't describe {type}." );
	}

	public override int Field( string path )
	{
		if ( fields.TryGetValue( path, out int offset ) ) return offset;
		var parts = path.Split( '.' );
		int type = Find( parts[0] );
		foreach ( var member in parts.Skip( 1 ) )
		{
			// Its own members, then those it inherits.
			int owner = type;
			while ( owner != 0 && !classes[owner].Members.Any( m => m.Name == member ) ) owner = classes[owner].Parent;
			if ( owner == 0 ) throw new InvalidDataException( $"Havok tagfile's {classes[type].Name} has no {member}." );
			var found = classes[owner].Members.First( m => m.Name == member );
			offset += found.Offset;
			type = found.Type;
		}
		return fields[path] = offset;
	}

	public override int Size( string type )
	{
		int c = Find( type );
		while ( c != 0 && classes[c].Size == 0 ) c = classes[c].Parent; // hkQsTransform is a hkQsTransformf by another name
		return c != 0 ? classes[c].Size : throw new InvalidDataException( $"Havok tagfile doesn't lay {type} out." );
	}
}

/// <summary>
/// Skeletons and the animations bound to them, decoded to one local pose per frame (Havok space, metres). Spline
/// decoding follows the sampler of hkaSplineCompressedAnimation in SonicGenerations.exe (0x84B340) and the decoders it
/// calls; the remaster's clips hold the same data.
/// </summary>
static class HavokAnimation
{
	public record struct Pose( System.Numerics.Vector3 Translation, System.Numerics.Quaternion Rotation, System.Numerics.Vector3 Scale );

	/// <summary>An hkaSkeleton's name and its hkaBones' names.</summary>
	public static (string Name, string[] Bones) ReadSkeleton( HavokFile h )
	{
		foreach ( var (skeleton, type) in h.Objects )
		{
			if ( type != "hkaSkeleton" ) continue;
			var (bones, count) = h.Array( skeleton + h.Field( "hkaSkeleton.bones" ) );
			int size = h.Size( "hkaBone" ), name = h.Field( "hkaBone.name" );
			return (h.Str( h.Pointer( skeleton + h.Field( "hkaSkeleton.name" ) ) ), Enumerable.Range( 0, count ).Select( i => h.Str( h.Pointer( bones + i * size + name ) ) ).ToArray());
		}
		return (null, []);
	}

	/// <summary>
	/// The animation an hkaAnimationBinding binds to <paramref name="skeleton"/>: each track's skeleton bone (from
	/// transformTrackToBoneIndices; track i drives bone i without a table), the frame rate and every frame's track
	/// poses. Null when nothing binds to it.
	/// </summary>
	public static (int[] TrackBones, float FrameRate, List<Pose[]> Frames)? Read( HavokFile h, string skeleton )
	{
		// Some clips (the Spinner's idle and wing loops) were exported bound to a placeholder skeleton named "Root";
		// their tracks still follow the archive's skeleton, so they're taken when nothing binds to it by name.
		var bindings = h.Objects.Where( o => o.Type == "hkaAnimationBinding" ).Select( o => (o.Offset, Name: h.Str( h.Pointer( o.Offset + h.Field( "hkaAnimationBinding.originalSkeletonName" ) ) )) ).ToList();
		var chosen = bindings.Where( b => b.Name == skeleton ).Concat( bindings.Where( b => b.Name == "Root" ) ).Take( 1 );
		foreach ( var (binding, _) in chosen )
		{
			int animation = h.Pointer( binding + h.Field( "hkaAnimationBinding.animation" ) ), tracks = h.I32( animation + h.Field( "hkaAnimation.numberOfTransformTracks" ) );
			var (table, mapped) = h.Array( binding + h.Field( "hkaAnimationBinding.transformTrackToBoneIndices" ) );
			var bones = Enumerable.Range( 0, tracks ).Select( i => i < mapped ? h.I16( table + i * 2 ) : i ).ToArray();

			switch ( h.Type( animation ) )
			{
				case "hkaSplineCompressedAnimation":
					return (bones, 1 / h.F32( animation + h.Field( "hkaSplineCompressedAnimation.frameDuration" ) ), Spline( h, animation, tracks ));
				case "hkaInterleavedUncompressedAnimation":
				{
					// Every track of frame 0, then of frame 1...
					var (transforms, count) = h.Array( animation + h.Field( "hkaInterleavedUncompressedAnimation.transforms" ) );
					var frames = new List<Pose[]>();
					for ( int f = 0; f + tracks <= count; f += tracks )
						frames.Add( Enumerable.Range( f, tracks ).Select( i => QsTransform( h, transforms + i * 48 ) ).ToArray() );
					float duration = h.F32( animation + h.Field( "hkaAnimation.duration" ) );
					return (bones, frames.Count > 1 && duration > 0 ? (frames.Count - 1) / duration : 60, frames);
				}
				default:
					throw new NotSupportedException( $"Havok animation type {h.Type( animation )} isn't supported." );
			}
		}
		return null;
	}

	// hkQsTransform: translation, rotation, scale, each 16 bytes.
	static Pose QsTransform( HavokFile h, int at ) => new( h.Vector( at ), h.Quaternion( at + 16 ), h.Vector( at + 32 ) );

	/// <summary>
	/// hkaSplineCompressedAnimation: its data is cut into blocks of frames, found through blockOffsets. A block starts
	/// with four bytes per track (quantization, then position, rotation and scale masks), then holds every track's
	/// position, rotation and scale, each padded to four bytes.
	/// </summary>
	static List<Pose[]> Spline( HavokFile h, int a, int tracks )
	{
		int Member( string name ) => a + h.Field( "hkaSplineCompressedAnimation." + name );
		int frames = h.I32( Member( "numFrames" ) ), blocks = h.I32( Member( "numBlocks" ) );
		int perBlock = Math.Max( h.I32( Member( "maxFramesPerBlock" ) ) - 1, 1 ), maskSize = h.I32( Member( "maskAndQuantizationSize" ) );
		int blockOffsets = h.Array( Member( "blockOffsets" ) ).Data, data = h.Array( Member( "data" ) ).Data;
		var result = new List<Pose[]>( frames );
		for ( int f = 0; f < frames; f++ )
		{
			// The game samples a frame plus a fraction, the frame clamped to the second last: the final frame is the
			// end of the last segment.
			int frame = Math.Min( f, Math.Max( frames - 2, 0 ) );
			int block = Math.Min( frame / perBlock, blocks - 1 );
			float t = frame - block * perBlock + (f - frame);

			int masks = data + h.I32( blockOffsets + block * 4 ), at = masks + maskSize;
			var pose = new Pose[tracks];
			for ( int i = 0; i < tracks; i++ )
			{
				int quantization = h.U8( masks + i * 4 );
				pose[i].Translation = Vector( h, ref at, t, h.U8( masks + i * 4 + 1 ), quantization & 3, 0 );
				pose[i].Rotation = Rotation( h, ref at, t, h.U8( masks + i * 4 + 2 ), (quantization >> 2) & 15 );
				pose[i].Scale = Vector( h, ref at, t, h.U8( masks + i * 4 + 3 ), quantization >> 6, 1 );
			}
			result.Add( pose );
		}
		return result;
	}

	static int Align( int at, int to ) => (at + to - 1) & -to;

	/// <summary>
	/// A spline's header, { u16 lastControlPoint, u8 degree, u8 knots[lastControlPoint + degree + 2] } in frames. Returns
	/// the knot span holding <paramref name="t"/>, searched on the whole frame like the game does.
	/// </summary>
	static int Header( HavokFile h, ref int at, float t, out int degree, out int last, out int knots )
	{
		last = h.U16( at );
		degree = h.U8( at + 2 );
		knots = at + 3;
		at = knots + last + degree + 2;

		int u = (int)t;
		if ( u >= h.U8( knots + last + 1 ) ) return last;
		if ( u <= h.U8( knots ) ) return degree;
		for ( int low = degree, high = last + 1; ; )
		{
			int mid = (low + high) / 2;
			if ( u < h.U8( knots + mid ) ) high = mid;
			else if ( u < h.U8( knots + mid + 1 ) ) return mid;
			else low = mid;
		}
	}

	/// <summary>De Boor's algorithm over the degree + 1 control points ending at <paramref name="span"/>.</summary>
	static System.Numerics.Vector4 Evaluate( HavokFile h, Span<System.Numerics.Vector4> d, int degree, int span, int knots, float t )
	{
		for ( int r = 1; r <= degree; r++ )
			for ( int j = degree; j >= r; j-- )
			{
				float lo = h.U8( knots + span - degree + j ), hi = h.U8( knots + span + 1 + j - r );
				float alpha = hi > lo ? (t - lo) / (hi - lo) : 0;
				d[j] = d[j - 1] * (1 - alpha) + d[j] * alpha;
			}
		return d[degree];
	}

	/// <summary>
	/// A position or scale. Mask bits 0-2 make X/Y/Z one float; bits 4-6 make it a spline axis with a float min and max,
	/// whose control points are 8- or 16-bit (quantization 0 or 1) fractions of that range. Other axes keep the default.
	/// </summary>
	static System.Numerics.Vector3 Vector( HavokFile h, ref int at, float t, int mask, int quantization, float fallback )
	{
		int degree = 0, last = 0, knots = 0, span = 0;
		if ( (mask & 0xF0) != 0 ) span = Header( h, ref at, t, out degree, out last, out knots );
		at = Align( at, 4 );

		Span<float> value = [fallback, fallback, fallback];
		Span<float> min = stackalloc float[3], max = stackalloc float[3];
		for ( int axis = 0; axis < 3; axis++ )
		{
			if ( (mask & (1 << axis)) != 0 ) { value[axis] = h.F32( at ); at += 4; }
			else if ( (mask & (0x10 << axis)) != 0 ) { min[axis] = h.F32( at ); max[axis] = h.F32( at + 4 ); at += 8; }
		}

		if ( (mask & 0xF0) != 0 )
		{
			if ( quantization > 1 ) throw new NotSupportedException( $"Spline vector quantization {quantization} isn't supported." );
			at = Align( at, 2 );
			int size = quantization + 1, axes = System.Numerics.BitOperations.PopCount( (uint)(mask >> 4) & 7 );
			float range = size == 1 ? 255 : 65535;
			Span<System.Numerics.Vector4> points = stackalloc System.Numerics.Vector4[degree + 1];
			for ( int j = 0; j <= degree; j++ )
			{
				int p = at + (span - degree + j) * size * axes;
				for ( int axis = 0; axis < 3; axis++ )
				{
					if ( (mask & (0x10 << axis)) == 0 ) { points[j][axis] = value[axis]; continue; }
					float q = size == 1 ? h.U8( p ) : h.U16( p );
					points[j][axis] = min[axis] + q / range * (max[axis] - min[axis]);
					p += size;
				}
			}
			var v = Evaluate( h, points, degree, span, knots, t );
			value[0] = v.X; value[1] = v.Y; value[2] = v.Z;
			at += (last + 1) * size * axes;
		}

		at = Align( at, 4 );
		return new( value[0], value[1], value[2] );
	}

	/// <summary>A rotation: a spline of quaternions (mask bits 4-7), one quaternion (bits 0-3) or identity.</summary>
	static System.Numerics.Quaternion Rotation( HavokFile h, ref int at, float t, int mask, int quantization )
	{
		// ponytail: only the 40-bit format, the one every Generations animation uses; the exe has five more at 0x181BA18.
		if ( mask != 0 && quantization != 1 ) throw new NotSupportedException( $"Rotation quantization {quantization} isn't supported." );
		var q = System.Numerics.Quaternion.Identity;
		if ( (mask & 0xF0) != 0 )
		{
			int span = Header( h, ref at, t, out int degree, out int last, out int knots );
			Span<System.Numerics.Vector4> points = stackalloc System.Numerics.Vector4[degree + 1];
			for ( int j = 0; j <= degree; j++ )
			{
				var p = Quaternion40( h, at + (span - degree + j) * 5 );
				points[j] = new( p.X, p.Y, p.Z, p.W );
			}
			var v = Evaluate( h, points, degree, span, knots, t );
			q = System.Numerics.Quaternion.Normalize( new( v.X, v.Y, v.Z, v.W ) );
			at += (last + 1) * 5;
		}
		else if ( (mask & 0x0F) != 0 )
		{
			q = Quaternion40( h, at );
			at += 5;
		}
		at = Align( at, 4 );
		return q;
	}

	/// <summary>
	/// 40-bit quaternion (the exe's 0x866800): three 12-bit components, (v - 2047) / (2047 sqrt 2), filling x, y, z, w in
	/// order but skipping the one bits 36-37 name, which is rebuilt as sqrt( 1 - the others² ) and negated if bit 38 is set.
	/// </summary>
	static System.Numerics.Quaternion Quaternion40( HavokFile h, int at )
	{
		ulong bits = 0;
		for ( int i = 0; i < 5; i++ ) bits |= (ulong)h.U8( at + i ) << (8 * i);
		int missing = (int)(bits >> 36) & 3;
		Span<float> c = stackalloc float[4];
		float scale = 1 / (MathF.Sqrt( 2 ) * 2047), sum = 0;
		for ( int i = 0, slot = 0; i < 3; i++, slot++ )
		{
			if ( slot == missing ) slot++;
			c[slot] = (((int)(bits >> (12 * i)) & 0xFFF) - 2047) * scale;
			sum += c[slot] * c[slot];
		}
		c[missing] = MathF.Sqrt( MathF.Max( 0, 1 - sum ) ) * ((bits & (1ul << 38)) != 0 ? -1 : 1);
		return new( c[0], c[1], c[2], c[3] );
	}
}
