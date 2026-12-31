using System;
using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>Reads only the per-mesh texture hashes from a .kms (paired with each .cmdl). Layout: docs/formats/kms.md.</summary>
public static class KmsReader
{
	// Two header variants share one table layout; 245 files (many with "_mt" names) use the second.
	const uint Magic = 0x00c81371, MagicAlt = 0x00b253a3;
	const int ObjectTable = 0x40, ObjectSize = 0x50, MeshSize = 0x60;

	/// <summary>
	/// Stands in for an object that lists no meshes. Usually it has no .cmdl group; in a few models it has one,
	/// a 4-vertex quad that is not drawn (see <see cref="ModelLoader.Align"/>).
	/// </summary>
	public const uint EmptyObject = 0xFFFFFFFF;

	/// <summary>One hash per mesh, plus <see cref="EmptyObject"/> per mesh-less object, in file order. 0 = untextured.</summary>
	public static uint[] ReadTextureHashes( ReadOnlySpan<byte> data )
	{
		var entries = ReadEntries( data );
		var hashes = new uint[entries.Length];
		for ( int i = 0; i < entries.Length; i++ ) hashes[i] = entries[i].Hash;
		return hashes;
	}

	/// <summary>
	/// Where the model's centre sits in its stage (header +0x34, 3×f32). Big models (level pieces, wide props) are
	/// stored re-centred on this point; for the rest it is zero. World position = stored position + origin.
	/// </summary>
	public static Vector3 ReadOrigin( ReadOnlySpan<byte> data )
	{
		if ( data.Length < ObjectTable ) throw new FormatException( "kms: too short" );
		var c = new BinaryCursor( data, "kms" );
		if ( c.U32() is not (Magic or MagicAlt) ) throw new FormatException( "kms: bad magic" );
		c.Seek( 0x34 );
		return new Vector3( c.F32(), c.F32(), c.F32() );
	}

	// The primary count omits attached objects, whose records follow in the same table.
	static int ObjectCount( ref BinaryCursor c, bool includeExtras )
	{
		int primary = c.I32(), total = c.I32();
		if ( primary < 0 || (long)primary * ObjectSize + ObjectTable > c.Length )
			throw new FormatException( "kms: invalid object table" );
		if ( !includeExtras || total <= primary ) return primary;
		if ( (long)total * ObjectSize + ObjectTable > c.Length )
			throw new FormatException( "kms: invalid extended object table" );
		return total;
	}

	/// <summary>The stored bounds (header +0x1C, min then max), relative to <see cref="ReadOrigin"/>.</summary>
	public static (Vector3 Min, Vector3 Max) ReadBounds( ReadOnlySpan<byte> data )
	{
		if ( data.Length < ObjectTable ) throw new FormatException( "kms: too short" );
		var c = new BinaryCursor( data, "kms" );
		if ( c.U32() is not (Magic or MagicAlt) ) throw new FormatException( "kms: bad magic" );
		c.Seek( 0x1C );
		return (new Vector3( c.F32(), c.F32(), c.F32() ), new Vector3( c.F32(), c.F32(), c.F32() ));
	}

	/// <summary>
	/// Each object's parent (-1 for a root) and its offset from that parent (record +0x20, 3×f32, +0x2C parent).
	/// Objects are bones: their meshes' vertices are stored relative to them (characters, chains, hinged doors).
	/// </summary>
	public static KmsBone[] ReadBones( ReadOnlySpan<byte> data, bool includeExtras = false )
	{
		var c = new BinaryCursor( data, "kms" );
		if ( data.Length < ObjectTable || c.U32() is not (Magic or MagicAlt) ) throw new FormatException( "kms: bad magic" );
		int objects = ObjectCount( ref c, includeExtras );
		if ( objects < 0 || ObjectTable + (long)objects * ObjectSize > data.Length ) throw new FormatException( $"kms: bad object count {objects}" );
		var bones = new KmsBone[objects];
		for ( int j = 0; j < objects; j++ )
		{
			c.Seek( ObjectTable + j * ObjectSize + 0x20 );
			var offset = new Vector3( c.F32(), c.F32(), c.F32() );
			uint parent = c.U32();
			bones[j] = new KmsBone( parent < (uint)objects && parent != (uint)j ? (int)parent : -1, offset );
		}
		return bones;
	}

	/// <summary>One entry per mesh (texture hash and vertex count), plus <see cref="KmsEntry.Empty"/> per mesh-less object, in file order.</summary>
	public static KmsEntry[] ReadEntries( ReadOnlySpan<byte> data, bool includeExtras = false )
	{
		var c = new BinaryCursor( data, "kms" );
		if ( data.Length < ObjectTable || c.U32() is not (Magic or MagicAlt) ) throw new FormatException( "kms: bad magic" );
		int objects = ObjectCount( ref c, includeExtras );
		if ( objects < 0 || (long)objects * ObjectSize > data.Length ) throw new FormatException( $"kms: bad object count {objects}" );

		var result = new List<KmsEntry>();
		for ( int j = 0; j < objects; j++ )
		{
			int rec = ObjectTable + j * ObjectSize;
			c.Seek( rec + 4 );
			int meshes = c.I32();
			c.Seek( rec + 0x30 );
			int meshTable = c.I32();
			if ( meshes < 0 || meshes > 100000 ) throw new FormatException( $"kms: object {j} has bad mesh count {meshes}" );
			if ( meshes == 0 ) { result.Add( KmsEntry.Empty with { Object = j } ); continue; }
			for ( int i = 0; i < meshes; i++ )
			{
				c.Seek( meshTable + i * MeshSize + 4 );
				int verts = c.I32();
				result.Add( new KmsEntry( c.U32(), verts, j ) );
			}
		}
		return result.ToArray();
	}
}

/// <summary>A .kms object as a bone: its parent's index (-1 for none) and its offset from the parent, MGS2 mm.</summary>
public readonly record struct KmsBone( int Parent, Vector3 Offset );

/// <summary>A .kms mesh: its texture hash, vertex count and the object (bone) it belongs to.</summary>
public readonly record struct KmsEntry( uint Hash, int Vertices, int Object = -1 )
{
	/// <summary>A mesh-less object.</summary>
	public static readonly KmsEntry Empty = new( KmsReader.EmptyObject, 0 );
	public bool IsEmpty => Hash == KmsReader.EmptyObject;
}
