using System;
using System.Collections.Generic;
using System.IO;

namespace Prey.Formats;

// In here, so that these come before s&box's own types of the same names
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

/// <summary>An animation (.caf): how each bone that it moves turns and moves, relative to the bone it hangs on.</summary>
internal sealed class ClipFile
{
	/// <summary>The keys of one bone. Times are in frames. Empty where the bone stays as it rests.</summary>
	public sealed class Track
	{
		public float[] RotationTimes = Array.Empty<float>(), PositionTimes = Array.Empty<float>();
		public Quaternion[] Rotations = Array.Empty<Quaternion>();
		public Vector3[] Positions = Array.Empty<Vector3>();

		public bool Turns => Rotations.Length > 0;
		public bool Moves => Positions.Length > 0;

		public Quaternion RotationAt( float frame )
		{
			int next = Next( RotationTimes, frame, out float part );
			if ( next == 0 )
				return Rotations[0];
			if ( next == Rotations.Length )
				return Rotations[^1];
			return Quaternion.Normalize( Quaternion.Lerp( Rotations[next - 1], Rotations[next], part ) );
		}

		public Vector3 PositionAt( float frame )
		{
			int next = Next( PositionTimes, frame, out float part );
			if ( next == 0 )
				return Positions[0];
			if ( next == Positions.Length )
				return Positions[^1];
			return Vector3.Lerp( Positions[next - 1], Positions[next], part );
		}

		/// <summary>The first key after a moment, and how far along to it.</summary>
		static int Next( float[] times, float frame, out float part )
		{
			int next = Array.BinarySearch( times, frame );
			next = next >= 0 ? next + 1 : ~next;
			part = next > 0 && next < times.Length ? (frame - times[next - 1]) / (times[next] - times[next - 1]) : 0;
			return next;
		}
	}

	public Dictionary<uint, Track> Tracks { get; } = new();
	public float FrameRate { get; private set; } = 30;
	public int Start { get; private set; }
	public int End { get; private set; }

	/// <summary>How fast it's meant to carry the character, in metres per second.</summary>
	public float Speed { get; private set; }

	public int FrameCount => Math.Max( End - Start, 0 ) + 1;
	public float Length => Math.Max( End - Start, 1 ) / FrameRate;

	public static ClipFile Read( byte[] data )
	{
		var file = new ChunkFile( data );
		var clip = new ClipFile();
		foreach ( var chunk in file.Chunks )
		{
			int at = chunk.Offset;
			if ( chunk.Type == ChunkFile.MotionParameters )
			{
				clip.FrameRate = file.F32( at + 12 ) is > 0 and var seconds ? 1 / seconds : 30;
				clip.Start = file.I32( at + 16 );
				clip.End = file.I32( at + 20 );
				clip.Speed = file.F32( at + 24 );
			}
			else if ( chunk.Type == ChunkFile.Controller )
			{
				if ( chunk.Version != 0x829 )
					throw new InvalidDataException( $"Animation keys of version {chunk.Version:x}" );
				clip.Tracks[file.U32( at )] = ReadTrack( file, at );
			}
		}

		if ( clip.Tracks.Count == 0 )
			throw new InvalidDataException( "An animation without bones" );
		return clip;
	}

	static Track ReadTrack( ChunkFile file, int at )
	{
		int turns = file.U16( at + 4 ), moves = file.U16( at + 6 );
		int turnFormat = file.Data[at + 8], turnTimes = file.Data[at + 9], moveFormat = file.Data[at + 10], moveKeys = file.Data[at + 11], moveTimes = file.Data[at + 12];
		bool aligned = file.Data[at + 13] != 0;
		int o = at + 16;
		void Align()
		{
			if ( aligned )
				o = (o + 3) & ~3;
		}

		var track = new Track();
		if ( turns > 0 )
		{
			track.Rotations = new Quaternion[turns];
			for ( int i = 0; i < turns; i++ )
				track.Rotations[i] = ReadRotation( file, turnFormat, ref o );
			Align();
			track.RotationTimes = ReadTimes( file, turnTimes, turns, ref o );
			Align();

			// So that blending between keys takes the short way around
			for ( int i = 1; i < turns; i++ )
			{
				if ( Quaternion.Dot( track.Rotations[i - 1], track.Rotations[i] ) < 0 )
					track.Rotations[i] = -track.Rotations[i];
			}
		}

		if ( moves > 0 )
		{
			if ( moveFormat != 2 && moveFormat != 0 )
				throw new InvalidDataException( $"Positions of format {moveFormat}" );
			track.Positions = new Vector3[moves];
			for ( int i = 0; i < moves; i++, o += 12 )
				track.Positions[i] = new Vector3( file.F32( o ), file.F32( o + 4 ), file.F32( o + 8 ) );
			Align();
			// Some go by the times of the rotations
			track.PositionTimes = moveKeys == 0 ? track.RotationTimes : ReadTimes( file, moveTimes, moves, ref o );
			if ( track.PositionTimes.Length != moves )
				throw new InvalidDataException( "Positions without times" );
		}
		return track;
	}

	static float[] ReadTimes( ChunkFile file, int format, int count, ref int o )
	{
		var times = new float[count];
		for ( int i = 0; i < count; i++ )
		{
			switch ( format )
			{
				case 0: times[i] = file.F32( o ); o += 4; break;
				case 1: times[i] = file.U16( o ); o += 2; break;
				case 2: times[i] = file.Data[o]; o++; break;
				default: throw new InvalidDataException( $"Times of format {format}" );
			}
		}
		return times;
	}

	static Quaternion ReadRotation( ChunkFile file, int format, ref int o )
	{
		switch ( format )
		{
			case 0 or 1:
				o += 16;
				return new Quaternion( file.F32( o - 16 ), file.F32( o - 12 ), file.F32( o - 8 ), file.F32( o - 4 ) );

			case 5:
				{
					// The three smaller parts, and which one the largest is
					ulong bits = file.U16( o ) | (ulong)file.U16( o + 2 ) << 16 | (ulong)file.U16( o + 4 ) << 32;
					o += 6;
					return SmallestThree( (int)(bits >> 46) & 3, (bits & 0x7FFF) / 23170f, (bits >> 15 & 0x7FFF) / 23170f, (bits >> 30 & 0x7FFF) / 23170f );
				}

			case 8:
				{
					ulong bits = file.U64( o );
					o += 8;
					return SmallestThree( (int)(bits >> 62), (bits & 0x1FFFFF) / 1482909f, (bits >> 21 & 0x1FFFFF) / 1482909f, (bits >> 42 & 0xFFFFF) / 741454f );
				}

			default:
				throw new InvalidDataException( $"Rotations of format {format}" );
		}
	}

	static Quaternion SmallestThree( int largest, float a, float b, float c )
	{
		const float half = 0.70710678f;
		a -= half;
		b -= half;
		c -= half;
		float rest = MathF.Sqrt( Math.Max( 0, 1 - a * a - b * b - c * c ) );
		return Quaternion.Normalize( largest switch
		{
			0 => new Quaternion( rest, a, b, c ),
			1 => new Quaternion( a, rest, b, c ),
			2 => new Quaternion( a, b, rest, c ),
			_ => new Quaternion( a, b, c, rest ),
		} );
	}
}
