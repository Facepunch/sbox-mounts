namespace Marathon.Formats;

/// <summary>
/// An animation clip (tag class 0x8080AE01). See docs/animation-format.md.
///
/// A clip drives numbered slots. In a gun's own clips a slot is a bone of that gun's skeleton; in
/// the first-person clips it is a slot of the first-person rig. Each slot can have a scale, a
/// rotation and a translation, constant for the whole clip or animated in one of three layouts:
///   0x8080B13B  quantized frames (u16 quaternion xyzw, u16 translation within bounds)
///   0x8080B13E  raw frames (smallest-three quaternions, per-track translation range)
///   0x8080B13F  splines (keys at irregular frames with packed tangents), some tracks raw
/// Every layout stores its scale tracks first, then rotations, then translations.
/// Everything is expanded to one value per frame when the clip is read.
/// </summary>
public sealed class TigerClip
{
	public const float FramesPerSecond = 30f;

	public int Frames { get; private set; }
	public int Bones { get; private set; }
	public uint NameHash { get; private set; }
	public uint Layout { get; private set; }

	/// <summary>The rig the clip was made on (hashed name). See <see cref="GunRigOrder"/>.</summary>
	public uint Rig { get; private set; }

	/// <summary>Every rig the clip drives and how many slots each takes, in slot order.</summary>
	public (uint Rig, int Slots)[] Rigs { get; private set; } = [];

	public float Duration => Math.Max( Frames - 1, 1 ) / FramesPerSecond;

	/// <summary>Values per slot: one entry when constant, else one per frame. Null when the clip has none.</summary>
	Rotation[][] rot;
	Vector3[][] pos;
	float[][] scale;

	/// <summary>
	/// A wrist held to a named place on the gun, whatever the clip's own arm does: how strongly, for each
	/// frame. This is what fits one clip to guns of different shapes.
	/// </summary>
	/// <param name="Slot">The slot of the wrist that is held.</param>
	/// <param name="Reference">The slot the place belongs to: 3 is the gun.</param>
	/// <param name="Marker">Name hash of the mounting point.</param>
	/// <param name="Offsets">Where the wrist sits from the mounting point, for each frame.</param>
	public sealed record Pin( int Slot, int Reference, uint Marker, float[] Weights, Transform[] Offsets )
	{
		public Transform OffsetAt( float frame )
		{
			if ( Offsets.Length == 0 ) return Transform.Zero;
			var (a, b, t) = TigerClip.At( frame, Offsets.Length );
			return new Transform( Vector3.Lerp( Offsets[a].Position, Offsets[b].Position, t ), Rotation.Slerp( Offsets[a].Rotation, Offsets[b].Rotation, t ) );
		}

		public float At( float frame )
		{
			int i = Math.Clamp( (int)frame, 0, Weights.Length - 1 ), j = Math.Min( i + 1, Weights.Length - 1 );
			return Weights[i] + (Weights[j] - Weights[i]) * Math.Clamp( frame - i, 0, 1 );
		}
	}

	public IReadOnlyList<Pin> Pins { get; private set; } = [];

	/// <summary>
	/// Class 8080AD61, 64 bytes a pin: first slot of the chain, the wrist's slot, (at +18) the reference
	/// slot, (+20) the marker. A block of curves follows, one a pin: a list of u16 (0x4000 + n = the nth
	/// moving curve, 0x8000 + n = fixed), a u16 per frame for each moving one, then a scale and an
	/// offset for each pin. After them comes a block of raw tracks (0x8080B13E): each wrist's place from
	/// its mounting point. The wrist is where the clip's arm has it exactly when point x place is.
	/// </summary>
	IReadOnlyList<Pin> ReadPins( int frames )
	{
		uint U( int o ) => o + 4 <= d.Length ? BitConverter.ToUInt32( d, o ) : 0;
		int Find( uint kind, int from, int to )
		{
			for ( int o = from; o + 8 < to; o += 4 ) if ( U( o ) == kind ) return o;
			return -1;
		}
		int at = Find( 0x8080AD61, 8, d.Length );
		if ( at < 0 ) return [];
		long count = BitConverter.ToInt64( d, at - 8 );
		if ( count is <= 0 or > 8 ) return [];
		int n = (int)count, end = at + 8 + n * 64, kinds = Find( 0x8080B150, end, Math.Min( d.Length, end + 0x100 ) );
		if ( kinds < 0 || BitConverter.ToInt64( d, kinds - 8 ) != n ) return [];
		int scales = Find( 0x8080000F, kinds + 8, d.Length ), offsets = scales < 0 ? -1 : Find( 0x8080000F, scales + 8 + n * 4, d.Length );
		int keys = Find( 0x8080000A, kinds + 8, d.Length );
		if ( offsets < 0 || offsets + 8 + n * 4 > d.Length ) return [];
		var places = ReadPlaces( Find( 0x8080B13E, offsets, d.Length ), n, frames );
		var pins = new List<Pin>();
		for ( int i = 0; i < n; i++ )
		{
			int e = at + 8 + i * 64;
			float scale = BitConverter.ToSingle( d, scales + 8 + i * 4 ), offset = BitConverter.ToSingle( d, offsets + 8 + i * 4 );
			int kind = BitConverter.ToUInt16( d, kinds + 8 + i * 2 );
			var weights = new[] { offset };
			if ( kind >> 12 == 4 )
			{
				int first = keys + 8 + (kind & 0xFFF) * frames * 2;
				if ( keys < 0 || keys > scales || first + frames * 2 > scales ) return [];
				weights = new float[frames];
				for ( int f = 0; f < frames; f++ ) weights[f] = offset + scale * BitConverter.ToUInt16( d, first + f * 2 ) / 65535f;
			}
			pins.Add( new Pin( BitConverter.ToUInt16( d, e + 2 ), BitConverter.ToUInt16( d, e + 18 ), U( e + 20 ), weights, places?[i] ?? [] ) );
		}
		return pins;
	}

	/// <summary>The block of raw tracks behind the pins: a scale, a turn and a position for each.</summary>
	Transform[][] ReadPlaces( int kind, int pins, int frames )
	{
		int b = kind + 4;
		if ( kind < 0 || b + 0x48 > d.Length || U32( b + 0x10 ) != frames ) return null;
		int scales = U16( b + 2 );
		var (n, p) = Array( b + 0x18 );
		var (rn, rp) = Array( b + 0x28 );
		var (mn, mp) = Array( b + 0x38 );
		int ranges = scales + pins * 3;
		if ( U16( b + 4 ) != pins || U16( b + 6 ) != pins || n < frames * (scales + pins * 6) || rn < ranges || mn < ranges ) return null;
		int turns = p + scales * frames * 2, moves = turns + pins * frames * 6;
		var places = new Transform[pins][];
		for ( int t = 0; t < pins; t++ )
		{
			int ro = rp + (scales + t * 3) * 4, mo = mp + (scales + t * 3) * 4, track = t;
			var range = new Vector3( F32( ro ), F32( ro + 4 ), F32( ro + 8 ) );
			var min = new Vector3( F32( mo ), F32( mo + 4 ), F32( mo + 8 ) );
			places[t] = PerFrame( frames, f => new Transform( QuantPos( moves + (track * frames + f) * 6, min, range ), PackedRot( turns + (track * frames + f) * 6 ) ) );
		}
		return places;
	}

	byte[] d;

	public static TigerClip Read( byte[] data )
	{
		if ( data is null || data.Length < 0x1E0 ) return null;
		var c = new TigerClip { d = data };
		c.Parse();
		c.Pins = c.ReadPins( c.Frames );
		c.ReadCurves();
		c.d = null;
		return c;
	}

	readonly Dictionary<uint, float[]> curves = [];

	/// <summary>A named value, such as how hard a jet burns, at a (fractional) frame; 0 when the clip doesn't have it.</summary>
	public float Curve( uint name, float frame )
	{
		if ( !curves.TryGetValue( name, out var values ) ) return 0;
		var (a, b, t) = At( frame, values.Length );
		return values[a] + (values[b] - values[a]) * t;
	}

	/// <summary>
	/// Named values: the names are listed at 0x90, and the block at 0x20 (0x8080B14A) holds those that
	/// aren't in the first one: a u16 each (0x4000 + n = the nth moving one, 0x8000 + n = fixed), a u16 per
	/// frame for each moving one, then a scale and an offset for each. The first name's block, at 0x28, isn't read.
	/// </summary>
	void ReadCurves()
	{
		var (names, namesAt) = Array( 0x90 );
		int b = 0x20 + (int)I64( 0x20 );
		if ( names == 0 || b <= 0x20 || b + 0x60 > d.Length || U32( b - 4 ) != 0x8080B14A ) return;
		int count = U16( b + 2 ), frames = (int)U32( b + 12 );
		var (n, kinds) = Array( b + 0x10 );
		var (keys, keysAt) = Array( b + 0x20 );
		var (scales, scalesAt) = Array( b + 0x40 );
		var (offsets, offsetsAt) = Array( b + 0x50 );
		if ( count > names || n < count || scales < count || offsets < count ) return;
		for ( int i = 0; i < count; i++ )
		{
			float scale = F32( scalesAt + i * 4 ), offset = F32( offsetsAt + i * 4 );
			int kind = U16( kinds + i * 2 ), first = (kind & 0xFFF) * frames;
			var values = new[] { offset };
			if ( kind >> 12 == 4 && first + frames <= keys ) values = PerFrame( frames, f => offset + scale * U16( keysAt + (first + f) * 2 ) / 65535f );
			curves[U32( namesAt + (names - count + i) * 4 )] = values;
		}
	}

	ushort U16( int o ) => BitConverter.ToUInt16( d, o );
	long I64( int o ) => BitConverter.ToInt64( d, o );
	float F32( int o ) => BitConverter.ToSingle( d, o );
	uint U32( int o ) => BitConverter.ToUInt32( d, o );

	/// <summary>Inline array at o: {u64 count, u64 relative offset} -> header {count, class} -> data.</summary>
	(int Count, int Data) Array( int o )
	{
		long n = I64( o );
		if ( n <= 0 || n > 1_000_000 ) return (0, 0);
		long h = o + 8 + I64( o + 8 );
		if ( h < 0 || h + 16 > d.Length ) return (0, 0);
		return ((int)n, (int)h + 16);
	}

	int[] U16List( int o )
	{
		var (n, p) = Array( o );
		var r = new int[n];
		for ( int i = 0; i < n; i++ ) r[i] = U16( p + i * 2 );
		return r;
	}

	static Rotation Unit( float x, float y, float z, float w )
	{
		float len = MathF.Sqrt( x * x + y * y + z * z + w * w );
		return len > 1e-6f ? new Rotation( x / len, y / len, z / len, w / len ) : Rotation.Identity;
	}

	Rotation QuantRot( int o ) => Unit( U16( o ) / 32767.5f - 1, U16( o + 2 ) / 32767.5f - 1, U16( o + 4 ) / 32767.5f - 1, U16( o + 6 ) / 32767.5f - 1 );

	/// <summary>
	/// Rotation in the raw layout: a smallest-three quaternion in three u16. The top bits of the
	/// first two words name the dropped component (0 x, 1 y, 2 z, 3 w), which is the largest and
	/// positive; the low 15 bits of each word are the others in order, over ±1/√2.
	/// </summary>
	Rotation PackedRot( int o )
	{
		int a = U16( o ), b = U16( o + 2 ), c = U16( o + 4 );
		static float V( int w ) => ((w & 0x7FFF) / 16383.5f - 1f) * 0.70710678f;
		float p = V( a ), q = V( b ), r = V( c );
		float big = MathF.Sqrt( MathF.Max( 0, 1 - p * p - q * q - r * r ) );
		return ((a >> 15) | (b >> 15) << 1) switch
		{
			0 => Unit( big, p, q, r ),
			1 => Unit( p, big, q, r ),
			2 => Unit( p, q, big, r ),
			_ => Unit( p, q, r, big ),
		};
	}

	/// <summary>Rotation in the spline layout: signed w, x, y over 32767; z is what's left, negative when x's low bit is set.</summary>
	Vector4 SplineRot( int o )
	{
		float w = (short)U16( o ) / 32767f, x = (short)U16( o + 2 ) / 32767f, y = (short)U16( o + 4 ) / 32767f;
		float z = MathF.Sqrt( MathF.Max( 0, 1 - w * w - x * x - y * y ) );
		return new Vector4( x, y, (U16( o + 2 ) & 1) != 0 ? -z : z, w );
	}

	Vector3 QuantPos( int o, Vector3 min, Vector3 range ) =>
		min + new Vector3( U16( o ) / 65535f * range.x, U16( o + 2 ) / 65535f * range.y, U16( o + 4 ) / 65535f * range.z );

	static void Put<T>( T[][] table, int[] slots, int i, T[] values )
	{
		if ( i < slots.Length && slots[i] < table.Length ) table[slots[i]] = values;
	}

	void Parse()
	{
		Frames = U16( 0x140 );
		Bones = U16( 0x142 );
		NameHash = U32( 0x120 );
		var (rigs, rigAt) = Array( 0x170 );
		if ( rigs > 0 && rigAt + 4 <= d.Length ) Rig = U32( rigAt );
		if ( rigs is > 0 and < 8 && rigAt + rigs * 8 <= d.Length )
		{
			Rigs = new (uint, int)[rigs];
			for ( int i = 0; i < rigs; i++ ) Rigs[i] = (U32( rigAt + i * 8 ), U16( rigAt + i * 8 + 4 ));
		}
		rot = new Rotation[Bones][];
		pos = new Vector3[Bones][];
		scale = new float[Bones][];

		int[] constScale = U16List( 0xA8 ), constRot = U16List( 0xB8 ), constPos = U16List( 0xC8 );
		int[] animScale = U16List( 0xD8 ), animRot = U16List( 0xE8 ), animPos = U16List( 0xF8 );

		// Constant block (class 0x8080B13B at 0x198): counts, then scale range and min, then the
		// translation range and min.
		int nScale = U16( 0x19A ), nRot = U16( 0x19C ), nPos = U16( 0x19E );
		float scaleRange = F32( 0x1AC ), scaleMin = F32( 0x1B0 );
		var range = new Vector3( F32( 0x1B4 ), F32( 0x1B8 ), F32( 0x1BC ) );
		var min = new Vector3( F32( 0x1C0 ), F32( 0x1C4 ), F32( 0x1C8 ) );
		var (cn, cp) = Array( 0x1D0 );
		if ( cn >= nScale + nRot * 4 + nPos * 3 )
		{
			for ( int i = 0; i < nScale; i++ ) Put( scale, constScale, i, new[] { scaleMin + U16( cp + i * 2 ) / 65535f * scaleRange } );
			for ( int i = 0; i < nRot; i++ ) Put( rot, constRot, i, new[] { QuantRot( cp + (nScale + i * 4) * 2 ) } );
			for ( int i = 0; i < nPos; i++ ) Put( pos, constPos, i, new[] { QuantPos( cp + (nScale + nRot * 4 + i * 3) * 2, min, range ) } );
		}

		long rel = I64( 0x18 );
		if ( rel <= 0 || 0x18 + rel + 0x40 >= d.Length ) return;
		int b = (int)(0x18 + rel);
		Layout = U32( b - 4 );
		int aScale = U16( b + 2 ), aRot = U16( b + 4 ), aPos = U16( b + 6 );

		if ( Layout == 0x8080B13B )
		{
			int frames = (int)U32( b + 0x10 );
			float sRange = F32( b + 0x14 ), sMin = F32( b + 0x18 );
			var aRange = new Vector3( F32( b + 0x1C ), F32( b + 0x20 ), F32( b + 0x24 ) );
			var aMin = new Vector3( F32( b + 0x28 ), F32( b + 0x2C ), F32( b + 0x30 ) );
			var (n, p) = Array( b + 0x38 );
			if ( n < frames * (aScale + aRot * 4 + aPos * 3) ) return;
			for ( int t = 0; t < aScale; t++ ) Put( scale, animScale, t, PerFrame( frames, f => sMin + U16( p + (t * frames + f) * 2 ) / 65535f * sRange ) );
			int rb = p + aScale * frames * 2, pb = rb + aRot * frames * 8;
			for ( int t = 0; t < aRot; t++ ) Put( rot, animRot, t, PerFrame( frames, f => QuantRot( rb + (t * frames + f) * 8 ) ) );
			for ( int t = 0; t < aPos; t++ ) Put( pos, animPos, t, PerFrame( frames, f => QuantPos( pb + (t * frames + f) * 6, aMin, aRange ) ) );
		}
		else if ( Layout == 0x8080B13E )
		{
			int frames = (int)U32( b + 0x10 );
			var (n, p) = Array( b + 0x18 );
			// Ranges and minimums: one float per scale track, then three per translation track.
			var (rn, rp) = Array( b + 0x28 );
			var (mn, mp) = Array( b + 0x38 );
			if ( n < frames * (aScale + (aRot + aPos) * 3) || rn < aScale + aPos * 3 || mn < aScale + aPos * 3 ) return;
			for ( int t = 0; t < aScale; t++ )
			{
				float r = F32( rp + t * 4 ), m = F32( mp + t * 4 );
				Put( scale, animScale, t, PerFrame( frames, f => m + U16( p + (t * frames + f) * 2 ) / 65535f * r ) );
			}
			int rb = p + aScale * frames * 2, pb = rb + aRot * frames * 6;
			for ( int t = 0; t < aRot; t++ ) Put( rot, animRot, t, PerFrame( frames, f => PackedRot( rb + (t * frames + f) * 6 ) ) );
			for ( int t = 0; t < aPos; t++ )
			{
				int ro = rp + (aScale + t * 3) * 4, mo = mp + (aScale + t * 3) * 4;
				var r = new Vector3( F32( ro ), F32( ro + 4 ), F32( ro + 8 ) );
				var m = new Vector3( F32( mo ), F32( mo + 4 ), F32( mo + 8 ) );
				Put( pos, animPos, t, PerFrame( frames, f => QuantPos( pb + (t * frames + f) * 6, m, r ) ) );
			}
		}
		else if ( Layout == 0x8080B13F ) ParseSplines( b, aScale, aRot, aPos, animScale, animRot, animPos );
	}

	static T[] PerFrame<T>( int frames, Func<int, T> value )
	{
		var r = new T[frames];
		for ( int f = 0; f < frames; f++ ) r[f] = value( f );
		return r;
	}

	/// <summary>
	/// The spline layout. An offset per track (in u16s, all scale tracks, then rotations, then
	/// translations) points into the key array, or, when its top bit is set, into the raw array at
	/// its complement. A key block is { gap start (just before the offset), tangent start, gap
	/// count, keys }; gaps are the frame counts between keys. Every value is a segment of a cubic
	/// Hermite curve whose end tangents are the straight line plus a packed nibble's correction.
	/// </summary>
	void ParseSplines( int b, int aScale, int aRot, int aPos, int[] animScale, int[] animRot, int[] animPos )
	{
		var (rawN, rawP) = Array( b + 0x10 );
		var (keyN, keyP) = Array( b + 0x20 );
		var (gapN, gapP) = Array( b + 0x30 );
		var (tanN, tanP) = Array( b + 0x40 );
		var (_, rangeP) = Array( b + 0x50 );
		var (minN, minP) = Array( b + 0x60 );
		var (offN, offP) = Array( b + 0x70 );
		int total = aScale + aRot + aPos;
		if ( offN < total ) return;

		for ( int t = 0; t < total; t++ )
		{
			bool isScale = t < aScale, isRot = !isScale && t < aScale + aRot;
			int width = isScale ? 1 : 3, channels = isScale ? 1 : isRot ? 4 : 3;
			// Scale and translation tracks share the range list, in that order.
			int v = isScale ? t : t - aRot;
			float range = isRot ? 1 : v < minN ? F32( rangeP + v * 4 ) : 1;
			float min = isRot ? 0 : v < minN ? F32( minP + v * 4 ) : 0;

			Vector4 Key( int at )
			{
				if ( isRot ) return SplineRot( at );
				float C( int k ) => min + U16( at + k * 2 ) / 32767f * range;
				return isScale ? new Vector4( C( 0 ), 0, 0, 0 ) : new Vector4( C( 0 ), C( 1 ), C( 2 ), 0 );
			}

			var values = new Vector4[Frames];
			int off = U16( offP + t * 2 );
			if ( off >= 0x8000 )
			{
				int start = 0xFFFF - off;
				if ( start + Frames * width > rawN ) continue;
				for ( int f = 0; f < Frames; f++ ) values[f] = Key( rawP + (start + f * width) * 2 );
			}
			else
			{
				if ( off < 1 || off + 1 >= keyN ) continue;
				int gap = U16( keyP + (off - 1) * 2 ), tangent = U16( keyP + off * 2 ), gaps = U16( keyP + (off + 1) * 2 );
				if ( off + 2 + (gaps + 1) * width > keyN || gap + gaps > gapN || tangent + gaps * channels > tanN ) continue;

				int frame = 0;
				var from = Key( keyP + (off + 2) * 2 );
				values[0] = from;
				for ( int g = 0; g < gaps; g++ )
				{
					int length = d[gapP + gap + g];
					var to = Key( keyP + (off + 2 + (g + 1) * width) * 2 );
					if ( isRot && from.x * to.x + from.y * to.y + from.z * to.z + from.w * to.w < 0 ) to = -to;
					for ( int k = 1; k <= length && frame + k < Frames; k++ )
					{
						float s = (float)k / length;
						var value = Vector4.Zero;
						for ( int c = 0; c < channels; c++ )
						{
							byte packed = d[tanP + tangent + g * channels + c];
							value[c] = Hermite( from[c], to[c], packed, s, isRot ? 0.2f : 0.3f * range );
						}
						values[frame + k] = value;
					}
					frame += length;
					from = to;
				}
				for ( int f = frame + 1; f < Frames; f++ ) values[f] = from;
			}

			if ( isScale ) Put( scale, animScale, t, PerFrame( Frames, f => values[f].x ) );
			else if ( isRot ) Put( rot, animRot, t - aScale, PerFrame( Frames, f => Unit( values[f].x, values[f].y, values[f].z, values[f].w ) ) );
			else Put( pos, animPos, t - aScale - aRot, PerFrame( Frames, f => new Vector3( values[f].x, values[f].y, values[f].z ) ) );
		}
	}

	/// <summary>One curve segment. The high nibble bends its start, the low nibble its end; 7 is straight.</summary>
	static float Hermite( float a, float b, byte tangents, float t, float strength )
	{
		static float Bend( int nibble ) { float x = nibble / 7f - 1f; return x * MathF.Abs( x ); }
		float m0 = b - a + strength * Bend( tangents >> 4 );
		float m1 = b - a + strength * Bend( tangents & 15 );
		float t2 = t * t, t3 = t2 * t;
		return (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * m0 + (3 * t2 - 2 * t3) * b + (t3 - t2) * m1;
	}

	static (int A, int B, float T) At( float frame, int count )
	{
		int a = Math.Clamp( (int)frame, 0, count - 1 );
		return (a, Math.Min( a + 1, count - 1 ), Math.Clamp( frame - a, 0f, 1f ));
	}

	public bool HasRotation( int slot ) => (uint)slot < (uint)rot.Length && rot[slot] is not null;
	public bool HasPosition( int slot ) => (uint)slot < (uint)pos.Length && pos[slot] is not null;

	/// <summary>The slot's rotation at a (fractional) frame; identity when the clip has none.</summary>
	public Rotation RotationAt( int slot, float frame )
	{
		if ( !HasRotation( slot ) ) return Rotation.Identity;
		var (a, b, t) = At( frame, rot[slot].Length );
		return Rotation.Slerp( rot[slot][a], rot[slot][b], t );
	}

	/// <summary>The slot's translation in metres at a (fractional) frame; zero when the clip has none.</summary>
	public Vector3 PositionAt( int slot, float frame )
	{
		if ( !HasPosition( slot ) ) return Vector3.Zero;
		var (a, b, t) = At( frame, pos[slot].Length );
		return Vector3.Lerp( pos[slot][a], pos[slot][b], t );
	}

	/// <summary>The slot's scale. Clips hide a part (a spent magazine) by scaling it to nothing, so this never blends.</summary>
	public float ScaleAt( int slot, float frame )
	{
		if ( (uint)slot >= (uint)scale.Length || scale[slot] is null ) return 1f;
		return scale[slot][Math.Clamp( (int)frame, 0, scale[slot].Length - 1 )];
	}

	/// <summary>
	/// Whether a slot holds a whole local transform even in a clip of changes: the slots of a clip's
	/// second rig do (the Misriah's grip, the Biotoxic's canister).
	/// </summary>
	public bool IsWhole( int slot ) => Rigs.Length > 1 && slot >= Rigs[0].Slots;

	/// <summary>
	/// Whether the clip stores whole local transforms rather than changes from the rest pose.
	/// Both kinds exist among the guns' clips, with nothing found that marks which is which, so
	/// this compares the first frame's translations with the rest pose and with zero.
	/// </summary>
	/// <param name="slots">The slot that drives each bone.</param>
	public bool IsAbsolute( TigerSkeleton skeleton, int[] slots )
	{
		float asDelta = 0, asAbsolute = 0;
		for ( int i = 1; i < skeleton.Count; i++ )
		{
			if ( !HasPosition( slots[i] ) || (IsWhole( slots[i] ) && Rigs[0].Slots > 1) ) continue;
			var p = PositionAt( slots[i], 0 );
			asDelta += p.Length;
			asAbsolute += (p - skeleton.LocalPosition[i]).Length;
		}
		return asAbsolute < asDelta;
	}

	/// <summary>Writes the local pose at a frame into the arrays, starting from the rest pose.</summary>
	public void Sample( TigerSkeleton skeleton, float frame, Rotation[] localRot, Vector3[] localPos )
	{
		for ( int i = 0; i < skeleton.Count; i++ )
		{
			// Children of the root store absolute positions (the eye bone reads 1.66 m, the
			// pelvis its height); every other bone stores an offset from its rest position.
			bool top = skeleton.Parent[i] <= 0;
			localPos[i] = top && HasPosition( i ) ? PositionAt( i, frame ) : skeleton.LocalPosition[i] + PositionAt( i, frame );
			localRot[i] = top && HasRotation( i ) ? RotationAt( i, frame ) : skeleton.LocalRotation[i] * RotationAt( i, frame );
		}
	}
}
