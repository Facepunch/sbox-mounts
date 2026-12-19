using System;
using System.Collections.Generic;
using System.IO;
using TheSims4.Dbpf;

namespace TheSims4.Resources;

/// <summary>RCOL container parser (reference Python io.py RCOL.Serializer).
/// Payload: u32 version, cPublic, cExternal, cDelayed, cChunks; cChunks TGIs (I,T,G order);
/// cDelayed TGIs; cChunks x (offset,size) absolute pairs; root block data follows the tables.
/// Block refs: 0 = null; top nibble 0x0 PUBLIC / 0x1 PRIVATE (low 28 bits = 1-based index into
/// that list) / 0x3 DELAYED (index into Delayed TGIs, resolved externally by TGI).</summary>
public sealed class RcolContainer
{
	public sealed class Chunk
	{
		public required TgiKey Key { get; init; }
		public required byte[] Data { get; init; }
	}

	public List<Chunk> Public { get; } = new();
	public List<Chunk> Private { get; } = new();
	public List<TgiKey> Delayed { get; } = new();
	public byte[] RootData { get; private set; } = Array.Empty<byte>();
	public string RootTag => RootData.Length >= 4 ? System.Text.Encoding.ASCII.GetString( RootData, 0, 4 ) : "";

	RcolContainer() { }

	/// Wrap a bare chunk (payload starting at its tag) as a container with no embedded chunks.
	public static RcolContainer FromRawChunk( byte[] chunk ) => new() { RootData = chunk };

	public static RcolContainer Parse( byte[] payload )
	{
		if ( payload.Length < 20 ) throw new InvalidDataException( "RCOL payload too short" );
		var c = new RcolContainer();
		using var reader = new BinaryReader( new MemoryStream( payload ) );
		reader.ReadUInt32(); // version
		uint cPublic = reader.ReadUInt32();
		reader.ReadUInt32(); // cExternal (asserted 0 by reference reader; ignored)
		uint cDelayed = reader.ReadUInt32();
		uint cChunks = reader.ReadUInt32();
		var keys = new List<TgiKey>( (int)cChunks );
		for ( uint i = 0; i < cChunks; i++ ) keys.Add( ReadTgi( reader ) );
		for ( uint i = 0; i < cDelayed; i++ ) c.Delayed.Add( ReadTgi( reader ) );
		var spans = new List<(uint Offset, uint Size)>( (int)cChunks );
		for ( uint i = 0; i < cChunks; i++ ) spans.Add( ( reader.ReadUInt32(), reader.ReadUInt32() ) );
		long rootPos = reader.BaseStream.Position;
		for ( uint i = 0; i < cChunks; i++ )
		{
			var (offset, size) = spans[(int)i];
			if ( offset + size > payload.Length )
				throw new InvalidDataException( $"RCOL chunk {i} out of range ({offset}+{size} > {payload.Length})" );
			var data = new byte[size];
			Array.Copy( payload, (long)offset, data, 0, (int)size );
			var chunk = new Chunk { Key = keys[(int)i], Data = data };
			if ( i < cPublic ) c.Public.Add( chunk ); else c.Private.Add( chunk );
		}
		if ( rootPos < payload.Length )
		{
			c.RootData = new byte[payload.Length - rootPos];
			Array.Copy( payload, rootPos, c.RootData, 0, c.RootData.Length );
		}
		return c;
	}

	static TgiKey ReadTgi( BinaryReader reader )
	{
		ulong instance = reader.ReadUInt64();
		uint type = reader.ReadUInt32();
		uint group = reader.ReadUInt32();
		return new TgiKey( type, group, instance );
	}

	public static uint RefIndex( uint blockRef ) => blockRef & 0x0FFF_FFFF;
	public static uint RefKind( uint blockRef ) => blockRef & 0xF000_0000;

	/// <summary>Resolve a block ref to its TGI (delayed list or embedded chunk key), or null for ref 0 / external / out of range.</summary>
	public TgiKey? ResolveRefKey( uint blockRef )
	{
		if ( blockRef == 0 ) return null;
		uint idx = RefIndex( blockRef );
		if ( idx == 0 ) return null;
		idx--;
		return RefKind( blockRef ) switch
		{
			0x3000_0000u => idx < Delayed.Count ? Delayed[(int)idx] : null,
			0x0000_0000u => idx < Public.Count ? Public[(int)idx].Key : null,
			0x1000_0000u => idx < Private.Count ? Private[(int)idx].Key : null,
			_ => null,
		};
	}

	public bool TryGetChunkData( uint blockRef, out byte[] data )
	{
		data = Array.Empty<byte>();
		if ( blockRef == 0 ) return false;
		uint idx = RefIndex( blockRef );
		if ( idx == 0 ) return false;
		idx--;
		Chunk chunk = RefKind( blockRef ) switch
		{
			0x0000_0000u => idx < Public.Count ? Public[(int)idx] : null,
			0x1000_0000u => idx < Private.Count ? Private[(int)idx] : null,
			_ => null,
		};
		if ( chunk == null ) return false;
		data = chunk.Data;
		return true;
	}

	public string TagOf( byte[] data ) => data.Length >= 4 ? System.Text.Encoding.ASCII.GetString( data, 0, 4 ) : "";
}
