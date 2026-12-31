using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Wolf3D;

/// <summary>One retail MAPHEAD and its compressed GAMEMAPS.</summary>
internal sealed class MapArchive
{
	readonly byte[] data;
	readonly ushort tag;
	readonly Dictionary<int, int> offsets = new();

	public IEnumerable<int> Slots => offsets.Keys;
	public bool HasSlot( int slot ) => offsets.ContainsKey( slot );

	public MapArchive( ReadOnlySpan<byte> head, byte[] maps )
	{
		if ( head.Length < 2 ) throw new InvalidDataException( "Truncated MAPHEAD" );
		tag = ReadUInt16LittleEndian( head );
		data = maps;

		// ReadMapHead and IsRealMapHeader. Short tables and stale slots occur in retail files.
		int count = Math.Min( 100, (head.Length - 2) / 4 );
		for ( int i = 0; i < count; i++ )
		{
			int offset = ReadInt32LittleEndian( head[(2 + 4 * i)..] );
			if ( offset < 0 || offset > data.Length - 38 ) continue;
			var header = data.AsSpan( offset, 38 );
			if ( ReadUInt16LittleEndian( header[18..] ) != 64 || ReadUInt16LittleEndian( header[20..] ) != 64 ) continue;
			offsets.Add( i, offset );
		}
		if ( offsets.Count == 0 ) throw new InvalidDataException( "No retail map headers" );
	}

	public Level Decode( int slot )
	{
		if ( !offsets.TryGetValue( slot, out int offset ) ) throw new InvalidDataException( $"Unused map slot {slot}" );
		var name = data.AsSpan( offset + 22, 16 );
		int end = name.IndexOf( (byte)0 );
		return new Level( slot, Encoding.Latin1.GetString( end < 0 ? name : name[..end] ),
			Plane( offset, 0 ), Plane( offset, 1 ), Plane( offset, 2 ) );
	}

	ushort[] Plane( int offset, int index )
	{
		int start = ReadInt32LittleEndian( data.AsSpan( offset + index * 4 ) );
		int length = ReadUInt16LittleEndian( data.AsSpan( offset + 12 + index * 2 ) );
		if ( start < 0 || length == 0 )
		{
			if ( index == 2 ) return null;
			throw new InvalidDataException( $"Missing required plane {index}" );
		}
		if ( length < 2 || start > data.Length - length )
			throw new InvalidDataException( "Invalid plane span" );

		var source = data.AsSpan( start, length );
		var words = CarmackExpand( source[2..], ReadUInt16LittleEndian( source ) );

		return RlewExpand( words, tag );
	}

	internal static ushort[] CarmackExpand( ReadOnlySpan<byte> source, int size )
	{
		if ( size <= 0 || size > 65536 || size % 2 != 0 ) throw new InvalidDataException( "Invalid Carmack size" );
		var words = new ushort[size / 2];
		int at = 0, written = 0;
		while ( written < words.Length )
		{
			if ( at + 2 > source.Length ) throw new InvalidDataException( "Truncated Carmack word" );
			int count = source[at++], high = source[at++];
			if ( high is not (0xa7 or 0xa8) )
			{
				words[written++] = (ushort)(high << 8 | count);
				continue;
			}

			if ( at >= source.Length ) throw new InvalidDataException( "Truncated Carmack tag" );
			if ( count == 0 )
			{
				words[written++] = (ushort)(high << 8 | source[at++]);
				continue;
			}

			int from;
			if ( high == 0xa7 ) from = written - source[at++];
			else
			{
				if ( at + 2 > source.Length ) throw new InvalidDataException( "Truncated far reference" );
				from = ReadUInt16LittleEndian( source[at..] );
				at += 2;
			}
			if ( from < 0 || from >= written || written + count > words.Length )
				throw new InvalidDataException( "Invalid Carmack reference" );
			// Copy forward one word at a time. References may overlap their output.
			for ( int i = 0; i < count; i++ ) words[written++] = words[from++];
		}
		return words;
	}

	internal static ushort[] RlewExpand( ReadOnlySpan<ushort> words, ushort tag )
	{
		if ( words.IsEmpty || words[0] != 8192 ) throw new InvalidDataException( "Invalid expanded plane size" );
		var plane = new ushort[64 * 64];
		int at = 1, written = 0;
		while ( written < plane.Length )
		{
			if ( at >= words.Length ) throw new InvalidDataException( "Truncated RLEW plane" );
			ushort value = words[at++];
			if ( value != tag )
			{
				plane[written++] = value;
				continue;
			}
			if ( at + 2 > words.Length ) throw new InvalidDataException( "Truncated RLEW run" );
			int count = words[at++];
			if ( count == 0 || written + count > plane.Length ) throw new InvalidDataException( "Invalid RLEW run" );
			plane.AsSpan( written, count ).Fill( words[at++] );
			written += count;
		}
		return plane;
	}
}

/// <summary>Each scene receives independent planes. Keep DOS storage order and mirror X only at access.</summary>
internal sealed class Level
{
	readonly ushort[] geometry, entities, triggers;
	public int Slot { get; }
	public string Name { get; }

	public Level( int slot, string name, ushort[] geometry, ushort[] entities, ushort[] triggers )
	{
		Slot = slot;
		Name = name;
		this.geometry = geometry;
		this.entities = entities;
		this.triggers = triggers;
	}
	public ReadOnlySpan<ushort> Geometry => geometry;
	public ReadOnlySpan<ushort> Entities => entities;
	public ReadOnlySpan<ushort> Triggers => triggers;

	public static ushort? GetCell( ReadOnlySpan<ushort> plane, int x, int y ) =>
		plane.IsEmpty || (uint)x >= 64 || (uint)y >= 64 ? null : plane[y * 64 + 63 - x];
}
