using System;

namespace EvolutionEngine.Compression;

internal static partial class LzDecoder
{
	const int PieceSize = 1 << 16;

	static void DecodeMermaid( ReadOnlySpan<byte> body, int mode, ref LzOutput output, int size, ref int work )
	{
		if ( mode > 1 ) throw Entropy.Corrupt( "unknown Mermaid mode" );
		bool delta = mode == 0;
		int chunkStart = output.Start;
		int chunkEnd = chunkStart + size;

		var literals = Entropy.Read( ref body, size, ref work );
		var commands = Entropy.Read( ref body, size, ref work );
		int split = size > PieceSize ? ReadUInt16( ref body ) : commands.Length;

		// Offsets below 64 KiB, split into their high and low bytes when that compresses better.
		int nearCount = ReadUInt16( ref body );
		ReadOnlySpan<byte> nearHigh = default, near;
		if ( nearCount == 0xFFFF )
		{
			nearHigh = Entropy.Read( ref body, size >> 1, ref work );
			near = Entropy.Read( ref body, size >> 1, ref work );
			nearCount = near.Length;
			if ( nearHigh.Length != nearCount ) throw Entropy.Corrupt( "offset count mismatch" );
		}
		else
		{
			near = body[..(nearCount * 2)];
			body = body[near.Length..];
		}

		// Longer offsets, relative to the start of each 64 KiB piece.
		int counts = ReadUInt24( ref body );
		int count0 = counts >> 12, count1 = counts & 0xFFF;
		if ( count0 == 0xFFF ) count0 = ReadUInt16( ref body );
		if ( count1 == 0xFFF ) count1 = ReadUInt16( ref body );
		if ( size <= PieceSize && count1 != 0 ) throw Entropy.Corrupt( "unexpected far offsets" );
		var far0 = ReadFarOffsets( ref body, count0, chunkStart );
		var far1 = ReadFarOffsets( ref body, count1, chunkStart + PieceSize );

		int distance = 8, nextNear = 0;
		for ( int piece = 0; piece < 2 && chunkStart + piece * PieceSize < chunkEnd; piece++ )
		{
			int pieceStart = chunkStart + piece * PieceSize, pieceEnd = Math.Min( pieceStart + PieceSize, chunkEnd );
			var far = piece == 0 ? far0 : far1;
			int nextFar = 0;
			foreach ( int command in piece == 0 ? commands[..split] : commands[split..] )
			{
				int length;
				if ( command >= 24 )
				{
					CopyLiterals( ref output, ref literals, command & 7, distance );
					if ( command < 128 ) distance = Near( near, nearHigh );
					length = command >> 3 & 15;
				}
				else if ( command >= 3 )
				{
					distance = output.Position - pieceStart + far[nextFar++];
					length = command + 5;
				}
				else
				{
					length = body[0];
					body = body[1..];
					if ( length > 251 ) length += 4 * ReadUInt16( ref body );
					if ( command == 0 )
					{
						CopyLiterals( ref output, ref literals, length + 64, distance );
						if ( output.Position > pieceEnd ) throw Entropy.Corrupt( "literals cross a piece" );
						continue;
					}
					distance = command == 1 ? Near( near, nearHigh ) : output.Position - pieceStart + far[nextFar++];
					length += command == 1 ? 91 : 29;
				}
				output.CopyMatch( distance, length );
				if ( output.Position > pieceEnd ) throw Entropy.Corrupt( "match crosses a piece" );
			}
			CopyLiterals( ref output, ref literals, pieceEnd - output.Position, distance );
			if ( nextFar != far.Length ) throw Entropy.Corrupt( "unused far offsets" );
		}
		if ( !literals.IsEmpty || !body.IsEmpty || nextNear != nearCount ) throw Entropy.Corrupt( "Mermaid chunk not fully used" );

		int Near( ReadOnlySpan<byte> low, ReadOnlySpan<byte> high )
		{
			int i = nextNear++;
			return high.IsEmpty ? low[i * 2] | low[i * 2 + 1] << 8 : low[i] | high[i] << 8;
		}

		void CopyLiterals( ref LzOutput target, ref ReadOnlySpan<byte> source, int count, int distance )
		{
			if ( delta ) target.CopyDelta( ref source, count, distance );
			else target.CopyRaw( ref source, count );
		}
	}

	static int[] ReadFarOffsets( ref ReadOnlySpan<byte> src, int count, int position )
	{
		var offsets = new int[Math.Min( count, src.Length )];
		if ( offsets.Length != count ) throw Entropy.Corrupt( "too many far offsets" );
		for ( int i = 0; i < count; i++ )
		{
			int offset = ReadUInt24( ref src );
			if ( position >= 0xBFFFFF && offset >= 0xC00000 )
			{
				offset += src[0] << 22;
				src = src[1..];
			}
			if ( offset > position ) throw Entropy.Corrupt( "far offset outside the window" );
			offsets[i] = offset;
		}
		return offsets;
	}

	static int ReadUInt16( ref ReadOnlySpan<byte> src )
	{
		int value = src[0] | src[1] << 8;
		src = src[2..];
		return value;
	}

	static int ReadUInt24( ref ReadOnlySpan<byte> src )
	{
		int value = src[0] | src[1] << 8 | src[2] << 16;
		src = src[3..];
		return value;
	}
}
