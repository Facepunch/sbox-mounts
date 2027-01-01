using Sandbox.Mounting;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace SourceEngine2.Formats;

// A VSnap stores one column per attribute in a single block-compressed buffer.
sealed class ParticleSnapshot
{
	readonly Dictionary<string, ReadOnlyMemory<byte>> columns = new();
	readonly object[] strings;
	public int Count { get; }

	public ParticleSnapshot( byte[] bytes )
	{
		var resource = CompiledResource.Read( bytes );
		var metadata = resource.ReadData();
		strings = metadata.Items( "string_list" );
		Count = Convert.ToInt32( metadata["num_particles"] );
		if ( Count < 0 ) throw new InvalidDataException( "Invalid snapshot count" );

		var block = resource.GetBlock( "SNAP" );
		if ( block.Length < 4 ) throw new InvalidDataException( "Missing snapshot size" );
		int size = BinaryPrimitives.ReadInt32LittleEndian( block );
		var payload = block[4..];
		if ( size < 0 && (size & int.MaxValue) != payload.Length || size > (long)payload.Length * 9 )
			throw new InvalidDataException( "Invalid snapshot block size" );

		var buffer = size < 0 ? payload.ToArray() : new byte[size];
		if ( size > 0 ) Decode( payload, buffer );

		foreach ( Dictionary<string, object> column in metadata.Items( "attributes" ) )
		{
			int offset = Convert.ToInt32( column["data_offset"] );
			int length = Convert.ToInt32( column["data_size"] );
			if ( (uint)offset > buffer.Length || (uint)length > buffer.Length - offset )
				throw new InvalidDataException( "Snapshot attribute exceeds buffer" );
			columns.Add( (string)column["name"], buffer.AsMemory( offset, length ) );
		}
	}

	// A skin row contains four string indices followed by four weights. The native
	// particle attachment can follow a single bone, so only convert rigid bindings.
	public string[] RigidBones()
	{
		if ( !columns.TryGetValue( "skinning", out var column ) || column.Length != Count * 24L ) return null;
		var result = new string[Count];
		for ( int i = 0; i < Count; i++ )
		{
			var row = column.Span[(i * 24)..];
			for ( int j = 0; j < 4; j++ )
			{
				if ( BinaryPrimitives.ReadSingleLittleEndian( row[(8 + j * 4)..] ) <= 0 ) continue;
				var index = BinaryPrimitives.ReadUInt16LittleEndian( row[(j * 2)..] );
				if ( index >= strings.Length || result[i] is not null ) return null;
				result[i] = strings[index] as string;
			}
		}
		return result;
	}

	public float[] Scalars( string name, float scale = 1 )
	{
		if ( !columns.TryGetValue( name, out var column ) || column.Length != Count * 4L ) return null;
		var result = new float[Count];
		for ( int i = 0; i < Count; i++ )
			result[i] = BinaryPrimitives.ReadSingleLittleEndian( column.Span[(i * 4)..] ) * scale;
		return result;
	}

	public Vector3[] Vectors( string name )
	{
		if ( !columns.TryGetValue( name, out var column ) || column.Length != Count * 12L ) return null;
		var result = new Vector3[Count];
		for ( int i = 0; i < Count; i++ )
		{
			var row = column.Span[(i * 12)..];
			result[i] = new( BinaryPrimitives.ReadSingleLittleEndian( row ),
				BinaryPrimitives.ReadSingleLittleEndian( row[4..] ), BinaryPrimitives.ReadSingleLittleEndian( row[8..] ) );
		}
		return result;
	}

	// A mask describes sixteen literals or matches, least-significant bit first.
	static void Decode( ReadOnlySpan<byte> source, Span<byte> output )
	{
		int read = 0, written = 0;
		while ( written < output.Length )
		{
			if ( source.Length - read < 2 ) throw new InvalidDataException( "Truncated block-compressed mask" );
			int mask = BinaryPrimitives.ReadUInt16LittleEndian( source[read..] );
			read += 2;
			for ( int bit = 0; bit < 16 && written < output.Length; bit++, mask >>= 1 )
			{
				if ( (mask & 1) == 0 )
				{
					if ( read == source.Length ) throw new InvalidDataException( "Truncated block-compressed literal" );
					output[written++] = source[read++];
					continue;
				}

				if ( source.Length - read < 2 ) throw new InvalidDataException( "Truncated block-compressed match" );
				int match = BinaryPrimitives.ReadUInt16LittleEndian( source[read..] );
				read += 2;
				int distance = (match >> 4) + 1, length = (match & 15) + 3;
				if ( distance > written || length > output.Length - written ) throw new InvalidDataException( "Invalid block-compressed match" );
				for ( int i = 0; i < length; i++, written++ ) output[written] = output[written - distance];
			}
		}
	}
}
