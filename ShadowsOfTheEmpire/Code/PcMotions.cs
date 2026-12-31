using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Offsets are scoped to this level. Multiple slots may point into the same
	// chain. The samples stay in the existing .data buffer for the reader's lifetime.
	internal readonly record struct Motion( int Actor, int Offset, int Tag, int Frames, int Next, int FirstLink );
	internal readonly record struct Track( int Node, int Offset, int A, int B, int C );

	int Payload( int offset, int size )
	{
		Require( offset >= 4 && offset % 4 == 0 && offset <= BlockEnd - objectOrigin - size );
		return objectOrigin + offset;
	}

	internal IEnumerable<Motion> ReadMotions( Troop actor ) => Chains( actor.Index, actor.Offset, 196 );

	IEnumerable<Motion> Chains( int actor, int record, int first, int slots = 3 )
	{
		var seen = new HashSet<int>();
		for ( int slot = first; slot < first + 4 * slots; slot += 4 )
		{
			int offset = Big( objectOrigin + record + slot );
			var path = new HashSet<int>();
			while ( offset != 0 )
			{
				Require( path.Add( offset ) );
				int p = Payload( offset, 24 );
				int descriptor = Payload( Big( p - 4 ), 20 );
				int n = Big( descriptor + 16 );
				// DATA08 tgSh has 31 samples spaced three native frames apart.
				int last = Big( descriptor - 4 ) switch
				{
					0x74675368 when n == 31 => 91,
					0x61616e6d when n is 25 or 37 => 1 + (n - 1) * 5, // Suprosa C and Gall B
					_ => n
				};
				Require( n > 0 && n <= (BlockEnd - objectOrigin) / 4 &&
					((n == 1 && Big( descriptor + 8 ) == 0 && Big( descriptor + 12 ) == 0) ||
					(Big( descriptor + 8 ) == 0x3f800000 && BitConverter.Int32BitsToSingle( Big( descriptor + 12 ) ) == last)) );
				int next = Big( p + 16 );
				if ( seen.Add( offset ) )
					yield return new Motion( actor, offset, Big( descriptor - 4 ), n, next, Big( p + 12 ) );
				offset = next;
			}
		}
	}

	internal IEnumerable<Track> ReadTracks( Motion motion )
	{
		var seen = new HashSet<int>();
		int link = motion.FirstLink;
		Require( link != 0 );
		while ( link != 0 )
		{
			int p = Payload( link, 36 );
			int reference = Big( p + 4 );
			int node = ReadRoot( reference, default ).Node;
			Require( seen.Add( node ) );
			int offset = Big( p - 4 );
			int descriptor = Payload( offset, 116 );
			Require( Big( descriptor + 60 ) == 0x3f800000 );
			int end = offset - 40;
			// Walkers store X/Y, angles, Z. The palace droids store angles,
			// with translations interleaved by axis. Humanoid heights use the executable.
			bool walkerRoot = motion.Actor == -1 && Big( p + 8 ) == 0;
			bool interleaved = motion.Actor == -5 || motion.Tag >> 16 == 0x6132 || ((motion.Tag >> 16) is 0x6131 or 0x7467 && Big( p + 8 ) == 0);
			void CheckSeries( int field )
			{
				int values = Big( descriptor + field );
				if ( values == 0 ) return;
				end -= motion.Frames * 4;
				Require( end == values );
				Payload( values - 4, motion.Frames * 4 );
			}
			// IG-88 has the three translation channels after all rotations.
			if ( motion.Actor == -2 && Big( p + 8 ) == 0 )
			{
				CheckSeries( 100 ); CheckSeries( 96 ); CheckSeries( 92 );
			}
			// Fett uses per-axis interleaving. The crash Y channel is an
			// executable sample table reference, not a DATA15 series.
			if ( motion.Actor == -4 && Big( p + 8 ) == 0 ) interleaved = true;
			if ( walkerRoot ) CheckSeries( 100 );
			for ( int i = 76; i >= 68; i -= 4 )
			{
				if ( interleaved && !(motion.Tag == 0x42435348 && i == 72 && Big( descriptor + 96 ) == 0x090001fc) )
					CheckSeries( i + 24 );
				CheckSeries( i );
			}
			if ( walkerRoot ) { CheckSeries( 96 ); CheckSeries( 92 ); }
			yield return new Track( reference & 0xffffff, offset, Big( descriptor + 68 ),
				Big( descriptor + 72 ), Big( descriptor + 76 ) );
			link = Big( p + 8 );
		}
	}

	// The pointer addresses sample 2. At native frame 1 the value
	// four bytes before it reproduces the stored fractional poses.
	internal float Sample( Motion motion, int channel, int frame )
	{
		Require( (uint)frame < motion.Frames );
		float value = BitConverter.Int32BitsToSingle( Big( Payload( channel - 4, 4 * motion.Frames ) + frame * 4 ) );
		Require( float.IsFinite( value ) );
		return value;
	}
}
