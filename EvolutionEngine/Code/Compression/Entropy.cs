using System;

namespace EvolutionEngine.Compression;

/// <summary>Entropy-coded byte arrays, which hold every LZ command, literal, offset and length. Ported from lztans.</summary>
internal static partial class Entropy
{
	const int MaxDepth = 24;
	const int MaxArray = 1 << 18;
	const int WorkBudget = 16 << 20;

	/// <summary>Decodes the array at the start of <paramref name="src"/> and moves past it.</summary>
	/// <param name="src">The remaining input.</param>
	/// <param name="limit">Largest size the caller accepts.</param>
	/// <param name="work">Bytes decoded so far in this block. Nested arrays can cost far more than they produce.</param>
	/// <param name="depth">How many arrays this one is nested in.</param>
	public static ReadOnlySpan<byte> Read( scoped ref ReadOnlySpan<byte> src, int limit, scoped ref int work, int depth = 0 )
	{
		if ( depth > MaxDepth ) throw Corrupt( "arrays nested too deeply" );
		int first = src[0], type = first >> 4 & 7;
		if ( type == 0 )
		{
			int header = first >= 0x80 ? 2 : 3;
			int length = header == 2 ? (first << 8 | src[1]) & 0xFFF : first << 16 | src[1] << 8 | src[2];
			if ( length > limit ) throw Corrupt( "array larger than its limit" );
			var stored = src.Slice( header, length );
			src = src[(header + length)..];
			return stored;
		}

		int packed, size, start;
		if ( first >= 0x80 )
		{
			int bits = first << 16 | src[1] << 8 | src[2];
			packed = bits & 0x3FF;
			size = packed + (bits >> 10 & 0x3FF) + 1;
			start = 3;
		}
		else
		{
			uint bits = (uint)(src[1] << 24 | src[2] << 16 | src[3] << 8 | src[4]);
			packed = (int)(bits & 0x3FFFF);
			size = ((first & 15) << 14 | (int)(bits >> 18)) + 1;
			start = 5;
			if ( packed >= size ) throw Corrupt( "array does not shrink" );
		}
		if ( size > limit ) throw Corrupt( "array larger than its limit" );
		work += size;
		if ( work > WorkBudget ) throw Corrupt( "arrays decode to too much data" );

		var body = src.Slice( start, packed );
		src = src[(start + packed)..];
		return type switch
		{
			1 => DecodeTans( body, size ),
			2 => DecodeHuffman( body, size, false ),
			3 => DecodeRuns( body, size, ref work, depth ),
			4 => DecodeHuffman( body, size, true ),
			5 => DecodeParts( body, size, ref work, depth ),
			_ => throw Corrupt( "unknown array type" )
		};
	}

	static byte[] DecodeParts( ReadOnlySpan<byte> body, int size, ref int work, int depth )
	{
		int count = body[0] & 0x7F;
		if ( count < 2 || body.Length < 6 ) throw Corrupt( "too few array parts" );
		if ( body[0] >= 0x80 )
		{
			var output = ReadSliced( ref body, 1, size, ref work, depth )[0];
			if ( output.Length != size || !body.IsEmpty ) throw Corrupt( "sliced array size mismatch" );
			return output;
		}

		var result = new byte[size];
		int written = 0;
		body = body[1..];
		for ( int i = 0; i < count; i++ )
		{
			var part = Read( ref body, size - written, ref work, depth + 1 );
			part.CopyTo( result.AsSpan( written ) );
			written += part.Length;
		}
		if ( written != size || !body.IsEmpty ) throw Corrupt( "array parts size mismatch" );
		return result;
	}

	static byte[] DecodeRuns( ReadOnlySpan<byte> body, int size, ref int work, int depth )
	{
		var output = new byte[size];
		if ( body.Length == 1 )
		{
			output.AsSpan().Fill( body[0] );
			return output;
		}

		// Literals are read from the front and commands from the back.
		ReadOnlySpan<byte> data;
		if ( body[0] == 0 )
		{
			data = body[1..];
		}
		else
		{
			var head = Read( ref body, MaxArray, ref work, depth + 1 );
			var joined = new byte[head.Length + body.Length];
			head.CopyTo( joined );
			body.CopyTo( joined.AsSpan( head.Length ) );
			data = joined;
		}

		int written = 0;
		byte fill = 0;
		while ( !data.IsEmpty )
		{
			int command = data[^1], copy = 0, run = 0;
			if ( command == 1 )
			{
				fill = data[..^1][0];
				data = data[1..^1];
				continue;
			}
			if ( command is 0 or > 0x2F )
			{
				copy = ~command & 15;
				run = command >> 4;
				data = data[..^1];
			}
			else
			{
				int value = command << 8 | data[^2];
				data = data[..^2];
				if ( command >= 0x10 )
				{
					copy = value - 0x1000 & 63;
					run = value - 0x1000 >> 6;
				}
				else if ( command >= 9 ) run = (value - 0x8FF) * 128;
				else copy = (value - 0x1FF) * 64;
			}
			data[..copy].CopyTo( output.AsSpan( written ) );
			data = data[copy..];
			output.AsSpan( written + copy, run ).Fill( fill );
			written += copy + run;
		}
		if ( written != size ) throw Corrupt( "run-length size mismatch" );
		return output;
	}

	/// <summary>Reads arrays which were cut into intervals and regrouped by their statistics.</summary>
	public static byte[][] ReadSliced( ref ReadOnlySpan<byte> src, int outputs, int limit, ref int work, int depth = 0 )
	{
		if ( src[0] < 0x80 ) throw Corrupt( "bad sliced array header" );
		var sources = new byte[src[0] & 0x3F][];
		src = src[1..];
		var results = new byte[outputs][];
		int total = 0;
		if ( sources.Length == 0 )
		{
			for ( int i = 0; i < outputs; i++ )
			{
				results[i] = Read( ref src, limit - total, ref work, depth + 1 ).ToArray();
				total += results[i].Length;
			}
			return results;
		}
		for ( int i = 0; i < sources.Length; i++ )
		{
			sources[i] = Read( ref src, limit - total, ref work, depth + 1 ).ToArray();
			total += sources[i].Length;
		}

		int header = src[0] | src[1] << 8;
		src = src[2..];
		bool combined = header >= 0x8000;
		var indices = Read( ref src, total, ref work, depth + 1 ).ToArray();
		byte[] exponents;
		if ( combined )
		{
			exponents = indices.Select( x => (byte)(x >> 4) ).ToArray();
			indices = indices.Select( x => (byte)(x & 15) ).ToArray();
		}
		else
		{
			if ( indices.Length < outputs ) throw Corrupt( "too few intervals" );
			exponents = Read( ref src, indices.Length - outputs, ref work, depth + 1 ).ToArray();
			if ( exponents.Length != indices.Length - outputs || exponents.Any( x => x > 16 ) ) throw Corrupt( "bad interval lengths" );
		}
		if ( indices.Length == 0 || indices[^1] != 0 ) throw Corrupt( "unterminated interval list" );

		var lengths = src[..(header & 0x3FFF)];
		src = src[lengths.Length..];
		var forward = new MsbReader( lengths );
		var backward = new MsbReader( lengths, true );
		var cursors = new int[sources.Length];
		int index = 0, entry = 0;
		var output = new MemoryStream();
		for ( int i = 0; i < outputs; i++ )
		{
			output.SetLength( 0 );
			while ( indices[index++] is var source && source != 0 )
			{
				int length = NextLength( ref forward, ref backward );
				output.Write( sources[source - 1].AsSpan( cursors[source - 1], length ) );
				cursors[source - 1] += length;
			}
			// A combined list also stores a length for the terminator.
			if ( combined ) NextLength( ref forward, ref backward );
			results[i] = output.ToArray();
		}
		if ( index != indices.Length || entry != exponents.Length || forward.Overrun || backward.Overrun ) throw Corrupt( "unused intervals" );
		for ( int i = 0; i < sources.Length; i++ )
			if ( cursors[i] != sources[i].Length ) throw Corrupt( "unused interval data" );
		return results;

		int NextLength( ref MsbReader even, ref MsbReader odd )
		{
			int exponent = exponents[entry];
			return (1 << exponent) + (int)((entry++ & 1) == 0 ? even.Read( exponent ) : odd.Read( exponent ));
		}
	}

	internal static InvalidDataException Corrupt( string reason ) => new( $"Corrupt compressed data: {reason}" );
}
