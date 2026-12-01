namespace CreationEngine.Formats;

/// <summary>
/// A spline compressed Havok animation.
/// </summary>
public sealed class HkxAnimation
{
	/// <summary>How far from its parent a bone could be.</summary>
	const float MaxOffset = 5000;

	/// <summary>How many tracks can be left out before it's more likely to have been misread.</summary>
	const int MaxInvalidTracks = 8;

	readonly byte[] data;
	readonly int framesPerBlock, maskSize;

	public int FrameCount { get; }
	public float Duration { get; }

	/// <summary>The bone that each track moves, or -1 for those that can't be used.</summary>
	public int[] Bones { get; }

	/// <summary>Whether it's applied on top of another animation.</summary>
	public bool IsAdditive { get; }

	/// <summary>The bones in each frame, by track.</summary>
	public BonePose[][] Frames { get; }

	/// <summary>How long an animation is, or zero if it can't be read.</summary>
	public static float ReadDuration( byte[] bytes )
	{
		var file = new HkxFile( bytes );
		int animation = file.Objects( "hkaSplineCompressedAnimation" ).FirstOrDefault( -1 );
		return animation < 0 ? 0 : file.Single( animation + 20 );
	}

	public HkxAnimation( byte[] bytes )
	{
		var file = new HkxFile( bytes );
		int animation = file.Objects( "hkaSplineCompressedAnimation" ).FirstOrDefault( -1 );
		if ( animation < 0 )
			throw new InvalidDataException( "No spline compressed animation." );

		Duration = file.Single( animation + 20 );
		int tracks = file.Int32( animation + 24 );
		FrameCount = file.Int32( animation + 56 );
		framesPerBlock = file.Int32( animation + 64 );
		maskSize = file.Int32( animation + 68 );

		var offsets = file.Array( animation + 88 );
		var content = file.Array( animation + 152 );
		data = file.Bytes( content.Start, content.Count );

		Bones = Enumerable.Range( 0, tracks ).ToArray();
		foreach ( var binding in file.Objects( "hkaAnimationBinding" ) )
		{
			var map = file.Array( binding + 32 );
			if ( map.Count == tracks )
				Bones = Enumerable.Range( 0, tracks ).Select( i => (int)file.Int16( map.Start + i * 2 ) ).ToArray();
			IsAdditive = (file.Int32( binding + 64 ) & 0xFF) != 0;
		}

		if ( FrameCount <= 0 || framesPerBlock < 2 || offsets.Count == 0 )
			throw new InvalidDataException( "Animation has no frames." );

		Frames = new BonePose[FrameCount][];
		for ( int i = 0; i < FrameCount; i++ )
			Frames[i] = new BonePose[tracks];
		for ( int block = 0; block < offsets.Count; block++ )
			ReadBlock( block, file.Int32( offsets.Start + block * 4 ), tracks );

		// Some have tracks without any numbers in them, mostly for bones that nothing is attached to.
		var invalid = Enumerable.Range( 0, tracks ).Where( track => Frames.Any( x => !IsValid( x[track] ) ) ).ToArray();
		if ( invalid.Length > MaxInvalidTracks )
			throw new InvalidDataException( "Animation has an invalid pose." );
		foreach ( int track in invalid )
			Bones[track] = -1;
	}

	static bool IsValid( BonePose bone ) => bone.Position.Length < MaxOffset && bone.Scale.Length < MaxOffset;

	void ReadBlock( int block, int offset, int tracks )
	{
		// Neighboring blocks share a frame.
		int first = block * (framesPerBlock - 1);
		int count = Math.Min( framesPerBlock, FrameCount - first );
		if ( count <= 0 )
			return;

		var masks = new Cursor( data, offset );
		var cursor = new Cursor( data, offset + maskSize );
		for ( int track = 0; track < tracks; track++ )
		{
			int quantization = masks.Byte(), position = masks.Byte(), rotation = masks.Byte(), scale = masks.Byte();
			var positions = ReadVectors( ref cursor, position, quantization & 3, 0, count );
			var rotations = ReadRotations( ref cursor, rotation, quantization >> 2 & 15, count );
			var scales = ReadVectors( ref cursor, scale, quantization >> 6 & 3, 1, count );
			for ( int i = 0; i < count; i++ )
				Frames[first + i][track] = new( At( positions, i ), At( rotations, i ), At( scales, i ) );
		}

		static T At<T>( T[] values, int index ) => values[Math.Min( index, values.Length - 1 )];
	}

	/// <summary>One value for each frame, or a single one if it never changes.</summary>
	static Vector3[] ReadVectors( ref Cursor cursor, int mask, int quantization, float identity, int frames )
	{
		var low = new float[] { identity, identity, identity };
		var range = new float[3];
		bool animated = (mask & 0x70) != 0;

		var spline = animated ? new Spline( ref cursor ) : default;
		cursor.Align( 4 );
		for ( int axis = 0; axis < 3; axis++ )
		{
			if ( (mask & 0x10 << axis) != 0 )
			{
				low[axis] = cursor.Single();
				range[axis] = cursor.Single() - low[axis];
			}
			else if ( (mask & 1 << axis) != 0 )
			{
				low[axis] = cursor.Single();
			}
		}

		if ( !animated )
			return [new( low[0], low[1], low[2] )];

		var points = new Vector4[spline.Count];
		for ( int i = 0; i < points.Length; i++ )
		{
			float Next( ref Cursor cursor, int axis )
			{
				if ( (mask & 0x10 << axis) == 0 ) return low[axis];
				return low[axis] + range[axis] * (quantization == 0 ? cursor.Byte() / 255f : cursor.UInt16() / 65535f);
			}
			points[i] = new( Next( ref cursor, 0 ), Next( ref cursor, 1 ), Next( ref cursor, 2 ), 0 );
		}
		cursor.Align( 4 );

		var result = new Vector3[frames];
		for ( int i = 0; i < frames; i++ )
		{
			var value = spline.Evaluate( points, i );
			result[i] = new( value.x, value.y, value.z );
		}
		return result;
	}

	static Vector4[] ReadRotations( ref Cursor cursor, int mask, int quantization, int frames )
	{
		Vector4[] result;
		if ( (mask & 0xF0) != 0 )
		{
			var spline = new Spline( ref cursor );
			cursor.Align( Alignment( quantization ) );
			var points = new Vector4[spline.Count];
			for ( int i = 0; i < points.Length; i++ )
			{
				points[i] = ReadQuaternion( ref cursor, quantization );
				// Control points are blended, so they have to be on the same side.
				if ( i > 0 && Dot( points[i], points[i - 1] ) < 0 )
					points[i] *= -1;
			}
			result = new Vector4[frames];
			for ( int i = 0; i < frames; i++ )
				result[i] = Normalize( spline.Evaluate( points, i ) );
		}
		else if ( (mask & 0x0F) != 0 )
		{
			cursor.Align( Alignment( quantization ) );
			result = [ReadQuaternion( ref cursor, quantization )];
		}
		else
		{
			result = [new( 0, 0, 0, 1 )];
		}
		cursor.Align( 4 );
		return result;
	}

	static int Alignment( int quantization ) => quantization switch
	{
		0 or 5 => 4,
		2 => 2,
		_ => 1,
	};

	static float Dot( Vector4 a, Vector4 b ) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

	static Vector4 Normalize( Vector4 q )
	{
		float length = MathF.Sqrt( Dot( q, q ) );
		return length > 1e-6f ? q * (1 / length) : new( 0, 0, 0, 1 );
	}

	static Vector4 ReadQuaternion( ref Cursor cursor, int quantization )
	{
		switch ( quantization )
		{
			case 0:
				return Polar( cursor.UInt32() );
			case 1:
			{
				const float Fraction = 0.000345436f;
				ulong bits = cursor.UInt32() | (ulong)cursor.Byte() << 32;
				float Component( int shift ) => ((int)(bits >> shift & 0xFFF) - 0x7FF) * Fraction;
				return SmallestThree( Component( 0 ), Component( 12 ), Component( 24 ), (int)(bits >> 36 & 3), (bits >> 38 & 1) != 0 );
			}
			case 2:
			{
				const float Fraction = 0.000043161f;
				int a = cursor.UInt16(), b = cursor.UInt16(), c = cursor.UInt16();
				float Component( int value ) => ((value & 0x7FFF) - 0x3FFF) * Fraction;
				return SmallestThree( Component( a ), Component( b ), Component( c ), b >> 14 & 2 | a >> 15 & 1, (c & 0x8000) != 0 );
			}
			case 5:
				return Normalize( new( cursor.Single(), cursor.Single(), cursor.Single(), cursor.Single() ) );
			default:
				throw new InvalidDataException( $"Unsupported rotation quantization {quantization}." );
		}
	}

	static Vector4 SmallestThree( float a, float b, float c, int missing, bool negative )
	{
		float d = MathF.Sqrt( Math.Max( 1 - a * a - b * b - c * c, 0 ) );
		if ( negative ) d = -d;
		return Normalize( missing switch
		{
			0 => new( d, a, b, c ),
			1 => new( a, d, b, c ),
			2 => new( a, b, d, c ),
			_ => new( a, b, c, d ),
		} );
	}

	static Vector4 Polar( uint bits )
	{
		float w = (bits >> 18 & 0x3FF) / 1023f;
		w = 1 - w * w;
		float both = bits & 0x3FFFF;
		float phi = MathF.Floor( MathF.Sqrt( both ) ), theta = 0;
		if ( phi > 0 )
		{
			theta = MathF.PI / 4 * (both - phi * phi) / phi;
			phi *= MathF.PI / 2 / 511;
		}
		float magnitude = MathF.Sqrt( Math.Max( 1 - w * w, 0 ) );
		float Sign( int bit ) => (bits >> bit & 1) != 0 ? -1 : 1;
		return Normalize( new(
			MathF.Sin( phi ) * MathF.Cos( theta ) * magnitude * Sign( 28 ),
			MathF.Sin( phi ) * MathF.Sin( theta ) * magnitude * Sign( 29 ),
			MathF.Cos( phi ) * magnitude * Sign( 30 ),
			w * Sign( 31 ) ) );
	}

	/// <summary>A B-spline's knots, whose times are in frames.</summary>
	readonly struct Spline
	{
		readonly int degree;
		readonly byte[] knots;

		/// <summary>How many control points it has.</summary>
		public int Count { get; }

		public Spline( ref Cursor cursor )
		{
			Count = cursor.UInt16() + 1;
			degree = cursor.Byte();
			if ( degree == 0 || degree >= Count )
				throw new InvalidDataException( "Invalid spline degree." );
			knots = cursor.Bytes( Count + degree + 1 );
		}

		public Vector4 Evaluate( Vector4[] points, float time )
		{
			int span = degree;
			while ( span < Count - 1 && time >= knots[span + 1] )
				span++;

			var values = points.AsSpan( span - degree, degree + 1 ).ToArray();
			for ( int level = 1; level <= degree; level++ )
			{
				for ( int i = degree; i >= level; i-- )
				{
					float start = knots[span - degree + i], end = knots[span + 1 + i - level];
					float amount = end > start ? (time - start) / (end - start) : 0;
					values[i] = values[i - 1] * (1 - amount) + values[i] * amount;
				}
			}
			return values[degree];
		}
	}

	struct Cursor( byte[] data, int start )
	{
		readonly byte[] data = data;
		int position = start;

		public byte[] Bytes( int count )
		{
			if ( count < 0 || count > data.Length - position )
				throw new InvalidDataException( "Animation is cut short." );
			var bytes = data.AsSpan( position, count ).ToArray();
			position += count;
			return bytes;
		}

		public byte Byte() => position < data.Length ? data[position++] : throw new InvalidDataException( "Animation is cut short." );
		public ushort UInt16() => (ushort)(Byte() | Byte() << 8);
		public uint UInt32() => UInt16() | (uint)UInt16() << 16;
		public float Single() => BitConverter.UInt32BitsToSingle( UInt32() );
		public void Align( int size ) => position = (position + size - 1) / size * size;
	}
}
