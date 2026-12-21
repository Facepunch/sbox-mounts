namespace Unity;

/// <summary>An <c>AnimationCurve</c>: Hermite keys, each with its own in and out slopes.</summary>
internal sealed class Curve
{
	public readonly record struct Key( float Time, float Value, float InSlope, float OutSlope, int WeightedMode, float InWeight, float OutWeight );

	public Key[] Keys { get; init; } = [];
	/// <summary>
	/// How the curve goes on before its first key and after its last, as Unity stores it: 0 ping-pongs, 1 repeats, 2 holds,
	/// as curves do unless set otherwise.
	/// </summary>
	public int PreInfinity { get; init; }
	public int PostInfinity { get; init; }

	public static Curve Read( ObjectReader reader )
	{
		var keys = reader.Array( () => new Key( reader.Single(), reader.Single(), reader.Single(), reader.Single(), reader.Int32(), reader.Single(), reader.Single() ) );
		reader.Align();
		var curve = new Curve { Keys = keys, PreInfinity = reader.Int32(), PostInfinity = reader.Int32() };
		reader.Skip( 4 ); // rotation order
		return curve;
	}

	public float Evaluate( float time )
	{
		if ( Keys.Length == 0 ) return 0;
		if ( Keys.Length == 1 ) return Keys[0].Value;
		float first = Keys[0].Time, last = Keys[^1].Time, span = last - first;
		if ( span > 0 && (time < first && PreInfinity is 0 or 1 || time > last && PostInfinity is 0 or 1) )
		{
			bool pingPong = (time < first ? PreInfinity : PostInfinity) == 0;
			float t = (time - first) / span;
			float cycle = MathF.Floor( t );
			t -= cycle;
			if ( pingPong && ((int)cycle & 1) != 0 ) t = 1 - t;
			time = first + t * span;
		}
		if ( time <= first ) return Keys[0].Value;
		if ( time >= last ) return Keys[^1].Value;

		int i = 1;
		while ( Keys[i].Time < time ) i++;
		var a = Keys[i - 1];
		var b = Keys[i];
		float dt = b.Time - a.Time;
		if ( dt <= 0 ) return b.Value;
		// A stepped key's slope is infinite: the value holds until the next key.
		if ( float.IsInfinity( a.OutSlope ) || float.IsInfinity( b.InSlope ) ) return a.Value;
		float s = (time - a.Time) / dt;
		bool weighted = (a.WeightedMode & 2) != 0 || (b.WeightedMode & 1) != 0;
		if ( weighted ) return Bezier( a, b, dt, s );
		float s2 = s * s, s3 = s2 * s;
		return (2 * s3 - 3 * s2 + 1) * a.Value + (s3 - 2 * s2 + s) * a.OutSlope * dt + (-2 * s3 + 3 * s2) * b.Value + (s3 - s2) * b.InSlope * dt;
	}

	/// <summary>A weighted segment is a cubic Bezier whose time isn't linear in its parameter, so it's found by bisection.</summary>
	static float Bezier( Key a, Key b, float dt, float s )
	{
		float outWeight = (a.WeightedMode & 2) != 0 ? a.OutWeight : 1f / 3;
		float inWeight = (b.WeightedMode & 1) != 0 ? b.InWeight : 1f / 3;
		float x1 = outWeight, x2 = 1 - inWeight;
		float y0 = a.Value, y1 = a.Value + a.OutSlope * dt * outWeight, y2 = b.Value - b.InSlope * dt * inWeight, y3 = b.Value;
		float lo = 0, hi = 1, u = s;
		for ( int i = 0; i < 24; i++ )
		{
			u = (lo + hi) * 0.5f;
			float x = Cubic( 0, x1, x2, 1, u );
			if ( x < s ) lo = u; else hi = u;
		}
		return Cubic( y0, y1, y2, y3, u );
	}

	static float Cubic( float p0, float p1, float p2, float p3, float u )
	{
		float v = 1 - u;
		return v * v * v * p0 + 3 * v * v * u * p1 + 3 * v * u * u * p2 + u * u * u * p3;
	}
}

/// <summary>A particle system's number: a constant, a curve, or a random pick between two of either.</summary>
internal sealed class MinMaxCurve
{
	/// <summary>0 constant, 1 curve, 2 random between two curves, 3 random between two constants.</summary>
	public int Mode { get; init; }
	public float Scalar { get; init; }
	public float MinScalar { get; init; }
	public Curve Max { get; init; }
	public Curve Min { get; init; }

	public static readonly MinMaxCurve Zero = new() { Max = new(), Min = new() };

	public static MinMaxCurve Read( ObjectReader reader )
	{
		int mode = reader.UInt16();
		reader.Align();
		var curve = new MinMaxCurve { Mode = mode, Scalar = reader.Single(), MinScalar = reader.Single(), Max = Curve.Read( reader ), Min = Curve.Read( reader ) };
		reader.Align();
		return curve;
	}

	public bool IsConstant => Mode == 0 || Mode == 3 && Scalar == MinScalar;

	/// <summary>The value at a time from 0 to 1 (of a particle's life, or the system's duration), for a random number from 0 to 1.</summary>
	public float Evaluate( float time, float random ) => Mode switch
	{
		1 => Max.Evaluate( time ) * Scalar,
		2 => float.Lerp( Min.Evaluate( time ), Max.Evaluate( time ), random ) * Scalar,
		3 => float.Lerp( MinScalar, Scalar, random ),
		_ => Scalar
	};

	/// <summary>The largest value it can take, for bounds and limits.</summary>
	public float Peak => Mode switch
	{
		1 => Max.Keys.Length == 0 ? 0 : Max.Keys.Max( k => MathF.Abs( k.Value ) ) * MathF.Abs( Scalar ),
		2 => MathF.Max( Max.Keys.Length == 0 ? 0 : Max.Keys.Max( k => MathF.Abs( k.Value ) ), Min.Keys.Length == 0 ? 0 : Min.Keys.Max( k => MathF.Abs( k.Value ) ) ) * MathF.Abs( Scalar ),
		3 => MathF.Max( MathF.Abs( Scalar ), MathF.Abs( MinScalar ) ),
		_ => MathF.Abs( Scalar )
	};
}

/// <summary>A <c>Gradient</c>: up to eight colour keys and eight alpha keys, at times stored as 16-bit fractions.</summary>
internal sealed class Gradient
{
	public (float Time, Vector3 Color)[] ColorKeys { get; init; } = [];
	public (float Time, float Alpha)[] AlphaKeys { get; init; } = [];
	/// <summary>0 blends between keys, 1 holds each key's colour until the next.</summary>
	public int Mode { get; init; }

	public static Gradient Read( ObjectReader reader )
	{
		var keys = new Color[8];
		for ( int i = 0; i < 8; i++ ) keys[i] = reader.Color();
		var colorTimes = new float[8];
		var alphaTimes = new float[8];
		for ( int i = 0; i < 8; i++ ) colorTimes[i] = reader.UInt16() / 65535f;
		for ( int i = 0; i < 8; i++ ) alphaTimes[i] = reader.UInt16() / 65535f;
		int mode = reader.Byte();
		reader.Skip( 1 ); // colour space
		int colors = Math.Min( (int)reader.Byte(), 8 );
		int alphas = Math.Min( (int)reader.Byte(), 8 );
		reader.Align();
		return new Gradient
		{
			Mode = mode,
			ColorKeys = [.. Enumerable.Range( 0, colors ).Select( i => (colorTimes[i], new Vector3( keys[i].r, keys[i].g, keys[i].b )) )],
			AlphaKeys = [.. Enumerable.Range( 0, alphas ).Select( i => (alphaTimes[i], keys[i].a) )]
		};
	}

	public Color Evaluate( float time )
	{
		var color = Sample( ColorKeys, time, Vector3.One, ( a, b, t ) => a + (b - a) * t );
		float alpha = Sample( AlphaKeys, time, 1f, ( a, b, t ) => a + (b - a) * t );
		return new Color( color.x, color.y, color.z, alpha );
	}

	T Sample<T>( (float Time, T Value)[] keys, float time, T fallback, Func<T, T, float, T> lerp )
	{
		if ( keys.Length == 0 ) return fallback;
		if ( time <= keys[0].Time ) return keys[0].Value;
		for ( int i = 1; i < keys.Length; i++ )
		{
			if ( time > keys[i].Time ) continue;
			if ( Mode == 1 ) return keys[i].Value;
			float span = keys[i].Time - keys[i - 1].Time;
			return lerp( keys[i - 1].Value, keys[i].Value, span > 0 ? (time - keys[i - 1].Time) / span : 1 );
		}
		return keys[^1].Value;
	}
}

/// <summary>A particle system's colour: a constant, a gradient, or a random pick between two of either.</summary>
internal sealed class MinMaxGradient
{
	/// <summary>0 colour, 1 gradient, 2 random between two colours, 3 random between two gradients, 4 a random point on the gradient.</summary>
	public int Mode { get; init; }
	public Color MinColor { get; init; }
	public Color MaxColor { get; init; }
	public Gradient Max { get; init; }
	public Gradient Min { get; init; }

	public static MinMaxGradient Read( ObjectReader reader )
	{
		int mode = reader.UInt16();
		reader.Align();
		return new MinMaxGradient { Mode = mode, MinColor = reader.Color(), MaxColor = reader.Color(), Max = Gradient.Read( reader ), Min = Gradient.Read( reader ) };
	}

	/// <summary>The colour at a time from 0 to 1, for a random number from 0 to 1.</summary>
	public Color Evaluate( float time, float random ) => Mode switch
	{
		1 => Max.Evaluate( time ),
		2 => Color.Lerp( MinColor, MaxColor, random ),
		3 => Color.Lerp( Min.Evaluate( time ), Max.Evaluate( time ), random ),
		4 => Max.Evaluate( random ),
		_ => MaxColor
	};
}
