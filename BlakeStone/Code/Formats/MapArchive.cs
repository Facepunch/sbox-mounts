using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace BlakeStone;

/// <summary>One retail MAPHEAD and its compressed MAPTEMP.</summary>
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
		if ( length < 2 || start > data.Length - length || length % 2 != 0 )
			throw new InvalidDataException( "Invalid plane span" );

		var source = data.AsSpan( start, length );
		var words = new ushort[length / 2];
		for ( int i = 0; i < words.Length; i++ )
			words[i] = ReadUInt16LittleEndian( source[(i * 2)..] );

		return RlewExpand( words, tag );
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
