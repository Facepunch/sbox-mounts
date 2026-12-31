using System;
using System.Buffers.Binary;

namespace FromSoftware;

/// <summary>A value that is either constant or a B-spline with one knot unit per frame.</summary>
readonly struct SplineTrack( Vector4[] points, byte[] knots, int degree )
{
	public Vector4 Sample( float time )
	{
		if ( points.Length == 1 ) return points[0];

		var span = degree;
		while ( span < points.Length - 1 && time >= knots[span + 1] ) span++;

		// Cox-de Boor: build up the weights of the control points affecting this span
		Span<float> weights = stackalloc float[degree + 1];
		weights[0] = 1;
		for ( var i = 1; i <= degree; i++ )
		{
			for ( var j = i - 1; j >= 0; j-- )
			{
				float from = knots[span - j], to = knots[span + i - j];
				var share = to > from ? weights[j] * (time - from) / (to - from) : 0;
				weights[j + 1] += weights[j] - share;
				weights[j] = share;
			}
		}

		var value = default( Vector4 );
		for ( var i = 0; i <= degree; i++ ) value += points[span - i] * weights[i];
		return value;
	}
}

/// <summary>Reads the tracks of one block of a spline-compressed animation, which must be read in order.</summary>
sealed class BlockReader( byte[] data, int position )
{
	const float Range40 = 0.70710678f / 2047;
	const float Range48 = 0.70710678f / 16383;

	int _at = position;

	public (SplineTrack Position, SplineTrack Rotation) ReadTrack( int track )
	{
		// Each track starts with its quantization, then which channels are constant or animated
		var mask = Take( track * 4, 4 );
		int quantization = mask[0], position = mask[1], rotation = mask[2], scale = mask[3];

		var positionTrack = ReadVector( position, quantization & 3, 0 );
		var rotationTrack = ReadRotation( rotation, quantization >> 2 & 15 );
		ReadVector( scale, quantization >> 6, 1 );
		return (positionTrack, rotationTrack);
	}

	ReadOnlySpan<byte> Take( int offset, int count ) => offset >= 0 && offset + count <= data.Length
		? data.AsSpan( offset, count )
		: throw new InvalidDataException( "Truncated Havok animation" );

	ReadOnlySpan<byte> Next( int count )
	{
		var bytes = Take( _at, count );
		_at += count;
		return bytes;
	}

	void Align( int size ) => _at = (_at + size - 1) / size * size;
	float NextSingle() => BinaryPrimitives.ReadSingleLittleEndian( Next( 4 ) );

	(int Points, int Degree, byte[] Knots) ReadKnots()
	{
		int points = BinaryPrimitives.ReadUInt16LittleEndian( Next( 2 ) ) + 1, degree = Next( 1 )[0];
		if ( degree is < 1 or > 7 || points <= degree ) throw new InvalidDataException( "Invalid Havok spline" );
		return (points, degree, Next( points + degree + 1 ).ToArray());
	}

	SplineTrack ReadVector( int mask, int quantization, float fallback )
	{
		if ( (mask & 0x70) == 0 )
		{
			var constant = new Vector4( fallback, fallback, fallback, fallback );
			for ( var axis = 0; axis < 3; axis++ )
				if ( (mask >> axis & 1) != 0 ) constant[axis] = NextSingle();
			return new( [constant], null, 0 );
		}

		if ( quantization > 1 ) throw new InvalidDataException( "Unsupported Havok vector quantization" );

		var (count, degree, knots) = ReadKnots();
		Align( 4 );

		Vector4 low = new( fallback, fallback, fallback, fallback ), range = default;
		for ( var axis = 0; axis < 3; axis++ )
		{
			if ( (mask >> axis + 4 & 1) != 0 )
			{
				low[axis] = NextSingle();
				range[axis] = NextSingle() - low[axis];
			}
			else if ( (mask >> axis & 1) != 0 ) low[axis] = NextSingle();
		}

		var points = new Vector4[count];
		for ( var i = 0; i < count; i++ )
		{
			points[i] = low;
			for ( var axis = 0; axis < 3; axis++ )
			{
				if ( (mask >> axis + 4 & 1) == 0 ) continue;
				var fraction = quantization == 0 ? Next( 1 )[0] / 255f : BinaryPrimitives.ReadUInt16LittleEndian( Next( 2 ) ) / 65535f;
				points[i][axis] += range[axis] * fraction;
			}
		}

		Align( 4 );
		return new( points, knots, degree );
	}

	SplineTrack ReadRotation( int mask, int quantization )
	{
		SplineTrack track;
		if ( (mask & 0xF0) != 0 )
		{
			var (count, degree, knots) = ReadKnots();
			AlignRotation( quantization );
			var points = new Vector4[count];
			for ( var i = 0; i < count; i++ ) points[i] = NextRotation( quantization );
			track = new( points, knots, degree );
		}
		else if ( (mask & 0x0F) != 0 )
		{
			AlignRotation( quantization );
			track = new( [NextRotation( quantization )], null, 0 );
		}
		else track = new( [new Vector4( 0, 0, 0, 1 )], null, 0 );

		Align( 4 );
		return track;
	}

	void AlignRotation( int quantization ) => Align( quantization switch { 2 => 2, 5 => 4, _ => 1 } );

	/// <summary>Three components are stored. The fourth, the largest, follows from the length being 1.</summary>
	Vector4 NextRotation( int quantization )
	{
		Vector3 stored;
		int missing;
		bool negative;
		switch ( quantization )
		{
			case 1:
				var bytes = Next( 5 );
				var packed = BinaryPrimitives.ReadUInt32LittleEndian( bytes ) | (ulong)bytes[4] << 32;
				stored = new Vector3( (int)(packed & 0xFFF) - 2047, (int)(packed >> 12 & 0xFFF) - 2047, (int)(packed >> 24 & 0xFFF) - 2047 ) * Range40;
				missing = (int)(packed >> 36 & 3);
				negative = (packed >> 38 & 1) != 0;
				break;
			case 2:
				var words = Next( 6 );
				int x = BinaryPrimitives.ReadUInt16LittleEndian( words ), y = BinaryPrimitives.ReadUInt16LittleEndian( words[2..] ), z = BinaryPrimitives.ReadUInt16LittleEndian( words[4..] );
				stored = new Vector3( (x & 0x7FFF) - 16383, (y & 0x7FFF) - 16383, (z & 0x7FFF) - 16383 ) * Range48;
				missing = y >> 14 & 2 | x >> 15;
				negative = z >> 15 != 0;
				break;
			case 5:
				return new Vector4( NextSingle(), NextSingle(), NextSingle(), NextSingle() );
			default:
				throw new InvalidDataException( $"Unsupported Havok rotation quantization {quantization}" );
		}

		var largest = MathF.Sqrt( MathF.Max( 0, 1 - stored.LengthSquared ) );
		if ( negative ) largest = -largest;

		Vector4 result = default;
		for ( int i = 0, next = 0; i < 4; i++ ) result[i] = i == missing ? largest : stored[next++];
		return result;
	}
}
