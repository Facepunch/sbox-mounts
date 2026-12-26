using System;

namespace EvolutionEngine.Compression;

internal static partial class LzDecoder
{
	/// <summary>How a Leviathan chunk picks the array each literal comes from.</summary>
	enum LiteralMode { Delta, Raw, DeltaFirst, DeltaPosition4, PreviousByte, DeltaPosition16 }

	static void DecodeLeviathan( ReadOnlySpan<byte> body, int modeValue, ref LzOutput output, int size, ref int work )
	{
		if ( modeValue > 5 ) throw Entropy.Corrupt( "unknown Leviathan mode" );
		var mode = (LiteralMode)modeValue;
		var codes = new SideCodes( ref body, size / 3, size / 5, ref work );

		ReadOnlySpan<byte> literals = default;
		byte[][] literalArrays = null;
		if ( mode <= LiteralMode.Raw ) literals = Entropy.Read( ref body, size, ref work );
		else literalArrays = Entropy.ReadSliced( ref body, mode switch { LiteralMode.DeltaFirst => 2, LiteralMode.DeltaPosition4 => 4, _ => 16 }, size, ref work );
		if ( mode == LiteralMode.DeltaFirst ) literals = literalArrays[0];
		var literalCursors = new int[16];

		// The commands are either one array, or eight picked by the output position.
		ReadOnlySpan<byte> commands = default;
		byte[][] lanes = null;
		var laneCursors = new int[8];
		int commandCount;
		if ( body[0] < 0x80 )
		{
			commands = Entropy.Read( ref body, size, ref work );
			commandCount = commands.Length;
		}
		else
		{
			if ( body[0] != 0x83 ) throw Entropy.Corrupt( "bad command header" );
			body = body[1..];
			lanes = Entropy.ReadSliced( ref body, 8, size, ref work );
			commandCount = lanes.Sum( x => x.Length );
		}
		codes.Resolve( body, out var offsets, out var lengths );

		// Literal lengths come from the front of the list and match lengths from the back.
		var recent = new int[7];
		Array.Fill( recent, 8 );
		int nextOffset = 0, front = 0, back = lengths.Length;
		for ( int i = 0; i < commandCount; i++ )
		{
			int command;
			if ( lanes is null )
			{
				command = commands[i];
			}
			else
			{
				int lane = output.Position - output.Start & 7;
				command = lanes[lane][laneCursors[lane]++];
			}

			int count = command >> 3 & 3, length = (command & 7) + 2;
			if ( count == 3 ) count = lengths[front++];
			CopyLiterals( ref output, ref literals, count );

			int slot = command >> 5;
			int distance = slot == 7 ? offsets[nextOffset++] : recent[slot];
			for ( int j = Math.Min( slot, 6 ); j > 0; j-- ) recent[j] = recent[j - 1];
			recent[0] = distance;

			if ( length == 9 ) length = lengths[--back] + 6;
			if ( front > back ) throw Entropy.Corrupt( "lengths exhausted" );
			output.CopyMatch( distance, length );
		}
		CopyLiterals( ref output, ref literals, output.Left );

		bool literalsUsed = literals.IsEmpty;
		for ( int i = mode == LiteralMode.DeltaFirst ? 1 : 0; i < (literalArrays?.Length ?? 0); i++ )
			literalsUsed &= literalCursors[i] == literalArrays[i].Length;
		if ( !literalsUsed || nextOffset != offsets.Length || front != back ) throw Entropy.Corrupt( "Leviathan chunk not fully used" );

		void CopyLiterals( ref LzOutput target, ref ReadOnlySpan<byte> source, int count )
		{
			if ( count == 0 ) return;
			int distance = recent[0];
			switch ( mode )
			{
				case LiteralMode.Raw:
					target.CopyRaw( ref source, count );
					break;
				case LiteralMode.Delta:
					target.CopyDelta( ref source, count, distance );
					break;
				case LiteralMode.DeltaFirst:
					LzOutput.CheckDistance( count, distance );
					target.WriteDelta( NextLiteral( 1 ), distance );
					target.CopyDelta( ref source, count - 1, distance );
					break;
				case LiteralMode.PreviousByte:
					for ( ; count > 0; count-- ) target.Write( NextLiteral( target.Previous >> 4 ) );
					break;
				default:
					LzOutput.CheckDistance( count, distance );
					for ( ; count > 0; count-- ) target.WriteDelta( NextLiteral( target.Position - target.Start & literalArrays.Length - 1 ), distance );
					break;
			}
		}

		byte NextLiteral( int array ) => literalArrays[array][literalCursors[array]++];
	}
}
