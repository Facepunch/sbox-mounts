using System;
using System.Collections.Generic;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal sealed class UnrealFont
{
	public readonly record struct Glyph( int X, int Y, int Width, int Height, byte Page );

	public Glyph[] Glyphs { get; }
	public int[] Pages { get; }
	public int Kerning { get; }
	readonly Dictionary<char, ushort> remap;

	public UnrealFont( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
		Glyphs = reader.ReadPackedArray( 17, b => new Glyph( ReadInt32LittleEndian( b ), ReadInt32LittleEndian( b[4..] ),
			ReadInt32LittleEndian( b[8..] ), ReadInt32LittleEndian( b[12..] ), b[16] ) );
		Pages = reader.ReadArray( 1, reader.ReadIndex );
		if ( reader.End - stream.Position < 9 ) throw new InvalidDataException( "Incomplete font metadata." );
		Kerning = reader.ReadInt32();
		var pairs = reader.ReadBlock( 4 ).AsSpan();
		if ( reader.End - stream.Position != 4 ) throw new InvalidDataException( "Invalid font remap table." );
		if ( reader.ReadInt32() == 0 ) return;

		remap = new( pairs.Length / 4 );
		while ( !pairs.IsEmpty )
		{
			remap[(char)ReadUInt16LittleEndian( pairs )] = ReadUInt16LittleEndian( pairs[2..] );
			pairs = pairs[4..];
		}
	}

	// Localized fonts use glyph slot 32 for characters missing from their table.
	public int GlyphIndex( char character ) => remap is null ? character : remap.GetValueOrDefault( character, (ushort)32 );
}
