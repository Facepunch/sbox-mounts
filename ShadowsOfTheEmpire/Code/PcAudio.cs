using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ShadowsOfTheEmpire;

// The installed game is read-only. Inspect headers at registration and recheck
// on first use, before allocating the engine input. Never retain a PCM copy.
internal static class PcAudio
{
	static void Require( bool valid )
	{
		if ( !valid ) throw new InvalidDataException( "Invalid Sdata audio stream" );
	}

	internal static void CheckWave( Stream file ) => InspectWave( file, stackalloc byte[16] );

	static (long Offset, int Size) InspectWave( Stream file, Span<byte> format )
	{
		long end = file.Length;
		Require( end is >= 44 and <= 16 * 1024 * 1024 );
		Span<byte> header = stackalloc byte[12];
		file.Position = 0;
		file.ReadExactly( header );
		Require( header.StartsWith( "RIFF"u8 ) && header[8..].SequenceEqual( "WAVE"u8 ) );
		// Some PC writers count the 12-byte RIFF prologue twice. In both
		// variants every physical chunk including padding must still fit.
		long declared = 8L + ReadUInt32LittleEndian( header[4..] );
		Require( declared == end || declared == end + 12 );

		int stride = 0, size = 0;
		long offset = 0, frames = -1;
		while ( file.Position < end )
		{
			file.ReadExactly( header[..8] );
			long length = ReadUInt32LittleEndian( header[4..] );
			long next = file.Position + length + (length & 1);
			Require( next <= end );
			if ( header.StartsWith( "fmt "u8 ) )
			{
				Require( stride == 0 && length is 16 or 18 );
				file.ReadExactly( format );
				if ( length == 18 )
				{
					file.ReadExactly( header[..2] );
					Require( ReadUInt16LittleEndian( header ) == 0 );
				}
				uint rate = ReadUInt32LittleEndian( format[4..] );
				int bits = ReadUInt16LittleEndian( format[14..] );
				stride = ReadUInt16LittleEndian( format[12..] );
				Require( ReadUInt16LittleEndian( format ) == 1 && ReadUInt16LittleEndian( format[2..] ) == 1 &&
					rate is 11025 or 22050 && bits is 8 or 16 && stride == bits / 8 &&
					ReadUInt32LittleEndian( format[8..] ) == rate * stride );
			}
			else if ( header.StartsWith( "fact"u8 ) )
			{
				Require( frames == -1 && length == 4 );
				file.ReadExactly( header[..4] );
				frames = ReadUInt32LittleEndian( header );
			}
			else if ( header.StartsWith( "data"u8 ) )
			{
				Require( stride != 0 && offset == 0 && length > 0 && length % stride == 0 );
				offset = file.Position;
				size = (int)length;
			}
			file.Position = next;
		}
		Require( offset != 0 && (frames == -1 || frames == size / stride) );
		return (offset, size);
	}

	internal static byte[] ReadWave( Stream file )
	{
		Span<byte> format = stackalloc byte[16];
		var (offset, size) = InspectWave( file, format );
		// Emit a standard PCM header. No resampling, gain or pitch changes.
		var wave = new byte[44 + size + (size & 1)];
		"RIFF"u8.CopyTo( wave );
		WriteInt32LittleEndian( wave.AsSpan( 4 ), wave.Length - 8 );
		"WAVEfmt "u8.CopyTo( wave.AsSpan( 8 ) );
		WriteInt32LittleEndian( wave.AsSpan( 16 ), 16 );
		format.CopyTo( wave.AsSpan( 20 ) );
		"data"u8.CopyTo( wave.AsSpan( 36 ) );
		WriteInt32LittleEndian( wave.AsSpan( 40 ), size );
		file.Position = offset;
		file.ReadExactly( wave.AsSpan( 44, size ) );
		return wave;
	}

	// A single Vorbis stream per track. Bound each page before handing the
	// original bytes to the engine decoder, including the final partial packet.
	internal static byte[] ReadMusic( Stream file )
	{
		Require( file.Length is >= 58 and <= 32 * 1024 * 1024 );
		var bytes = new byte[(int)file.Length];
		file.ReadExactly( bytes );
		ReadOnlySpan<byte> page = bytes;
		Require( page[26..].StartsWith( "\x01\x1e\x01vorbis"u8 ) );
		uint serial = ReadUInt32LittleEndian( page[14..] );
		uint sequence = 0;
		while ( !page.IsEmpty )
		{
			Require( page.Length >= 27 && page.StartsWith( "OggS\0"u8 ) &&
				ReadUInt32LittleEndian( page[14..] ) == serial && ReadUInt32LittleEndian( page[18..] ) == sequence &&
				((page[5] & 2) != 0) == (sequence == 0) );
			int count = page[26], size = 27 + count;
			Require( size <= page.Length );
			for ( int i = 0; i < count; ++i ) size += page[27 + i];
			Require( size <= page.Length && ((page[5] & 4) != 0) == (size == page.Length) );
			page = page[size..];
			++sequence;
		}
		return bytes;
	}
}
