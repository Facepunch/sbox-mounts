namespace CreationEngine.Formats;

/// <summary>
/// What an animation changes about a material. The shaders know these by number.
/// </summary>
public enum NifChannel
{
	OffsetU, OffsetV, ScaleU, ScaleV,
	Alpha, AlphaThreshold,
	EmissiveColor, EmissiveMultiple,
	FalloffStart, FalloffStop, FalloffStartOpacity, FalloffStopOpacity,
	Glossiness, SpecularStrength, SpecularColor,
	EnvironmentScale,
	RefractionStrength,
}

/// <summary>
/// Values that change over time. Those with a single component are repeated in all three.
/// </summary>
public sealed class NifCurve
{
	const int MaxIntervals = 1024;
	const float Tolerance = 0.002f;

	// Gamebryo's marker for a value that isn't there.
	const float NoValue = -3.4e38f;

	enum KeyType { Linear = 1, Quadratic = 2, Tension = 3, Constant = 5 }

	readonly record struct Key( float Time, Vector3 Value, Vector3 In, Vector3 Out );

	readonly Key[] keys;
	readonly KeyType type;

	NifCurve( Key[] keys, KeyType type )
	{
		this.keys = keys;
		this.type = type;
	}

	/// <summary>Null if an interpolator isn't of a kind that's known, or has no value.</summary>
	public static NifCurve Read( NifFile file, int interpolator )
	{
		bool isVector = file.TypeOf( interpolator ) == "NiPoint3Interpolator";
		if ( !isVector && file.TypeOf( interpolator ) != "NiFloatInterpolator" )
			return null;

		var reader = file.Open( interpolator );
		var value = ReadValue( ref reader, isVector );
		int data = reader.Int32();
		if ( file.TypeOf( data ) == (isVector ? "NiPosData" : "NiFloatData") )
		{
			reader = file.Open( data );
			int count = reader.Count( 8 );
			if ( count > 0 )
				return ReadKeys( ref reader, count, isVector );
		}
		return value.x > NoValue ? new NifCurve( [new Key( 0, value, default, default )], KeyType.Constant ) : null;
	}

	static Vector3 ReadValue( ref NifReader reader, bool isVector ) => isVector ? reader.Vector3() : new Vector3( reader.Single() );

	static NifCurve ReadKeys( ref NifReader reader, int count, bool isVector )
	{
		var type = (KeyType)reader.UInt32();
		var keys = new Key[count];
		for ( int i = 0; i < count; i++ )
		{
			float time = reader.Single();
			var value = ReadValue( ref reader, isVector );
			Vector3 before = default, after = default;
			if ( type == KeyType.Quadratic )
				(before, after) = (ReadValue( ref reader, isVector ), ReadValue( ref reader, isVector ));
			else if ( type == KeyType.Tension )
				reader.Skip( 12 );

			if ( !float.IsFinite( time ) || !float.IsFinite( value.Length + before.Length + after.Length ) )
				throw new InvalidDataException( "NIF animation has an invalid key." );
			keys[i] = new Key( time, value, before, after );
		}
		return new NifCurve( keys, type );
	}

	public Vector3 Evaluate( float time )
	{
		int next = 0;
		while ( next < keys.Length && keys[next].Time <= time )
			next++;
		if ( next == 0 ) return keys[0].Value;
		if ( next == keys.Length || type == KeyType.Constant ) return keys[next - 1].Value;

		var (from, to) = (keys[next - 1], keys[next]);
		float t = (time - from.Time) / (to.Time - from.Time);
		if ( type != KeyType.Quadratic )
			return from.Value + (to.Value - from.Value) * t;

		// Tangents are already scaled by the time between their keys.
		float t2 = t * t, t3 = t2 * t;
		return from.Value * (2 * t3 - 3 * t2 + 1) + to.Value * (3 * t2 - 2 * t3) + from.Out * (t3 - 2 * t2 + t) + to.In * (t3 - t2);
	}

	/// <summary>
	/// Values at even intervals from <paramref name="start"/> to <paramref name="stop"/>, as few as come close.
	/// </summary>
	public Vector3[] Sample( float start, float stop )
	{
		const int checkCount = 256;
		Vector3 At( float amount ) => Evaluate( start + (stop - start) * amount );

		// Compared all the way through, as well as where each key is.
		var checks = keys.Select( x => (x.Time - start) / (stop - start) ).Where( x => x is > 0 and < 1 )
			.Concat( Enumerable.Range( 0, checkCount + 1 ).Select( x => x / (float)checkCount ) )
			.Select( x => (Amount: x, Value: At( x )) ).ToArray();
		if ( checks.All( x => x.Value == checks[0].Value ) )
			return [checks[0].Value];
		float tolerance = checks.Max( x => (x.Value - checks[0].Value).Length ) * Tolerance;

		for ( int intervals = 1; ; intervals *= 2 )
		{
			var samples = Enumerable.Range( 0, intervals + 1 ).Select( x => At( x / (float)intervals ) ).ToArray();
			if ( intervals == MaxIntervals || checks.All( x => (Interpolate( samples, x.Amount ) - x.Value).Length <= tolerance ) )
				return samples;
		}
	}

	/// <summary>As the shaders do.</summary>
	public static Vector3 Interpolate( Vector3[] samples, float amount )
	{
		float position = amount * (samples.Length - 1);
		int index = Math.Clamp( (int)position, 0, samples.Length - 1 );
		var next = samples[Math.Min( index + 1, samples.Length - 1 )];
		return samples[index] + (next - samples[index]) * (position - index);
	}
}

/// <summary>
/// How a channel of a material changes, over and over.
/// </summary>
/// <param name="Channel">What changes.</param>
/// <param name="Samples">Its values, at even intervals.</param>
/// <param name="Rate">How many times it goes through them in a second.</param>
/// <param name="Phase">How far through them it starts out.</param>
/// <param name="Reverses">Whether it goes back through them in between.</param>
public sealed record NifTrack( NifChannel Channel, Vector3[] Samples, float Rate, float Phase, bool Reverses );

/// <summary>
/// Reads the controllers that animate a material.
/// </summary>
public sealed class NifAnimation
{
	const int MaxControllers = 64;

	[Flags]
	enum ControllerFlags
	{
		Reverse = 1 << 1,
		Clamp = 1 << 2,
		Active = 1 << 3,
		Managed = 1 << 5,
	}

	readonly record struct Playback( int Interpolator, ControllerFlags Flags, float Frequency, float Phase, float Start, float Stop );

	readonly NifFile file;
	readonly Dictionary<int, Playback> idle;

	/// <summary>Tracks by what they change. Those that stay the same have a single sample.</summary>
	public Dictionary<NifChannel, NifTrack> Tracks { get; } = [];

	public NifAnimation( NifFile file )
	{
		this.file = file;
		idle = ReadIdle( file );
	}

	/// <summary>
	/// Add what animates the block at <paramref name="target"/>, starting from its first controller.
	/// </summary>
	public void Add( int target, int controller )
	{
		for ( int i = 0; i < MaxControllers && file.IsBlock( controller ); i++ )
			controller = AddController( target, controller );
	}

	/// <summary>Gives back the next one.</summary>
	int AddController( int target, int index )
	{
		var reader = file.Open( index );
		int next = reader.Int32();
		var flags = (ControllerFlags)reader.UInt16();
		float frequency = reader.Single();
		float phase = reader.Single();
		float start = reader.Single();
		float stop = reader.Single();
		if ( reader.Int32() != target || reader.Remaining < 4 )
			return next;

		var playback = new Playback( reader.Int32(), flags, frequency, phase, start, stop );
		int variable = reader.Remaining >= 4 ? reader.Int32() : 0;
		if ( ChannelOf( file.TypeOf( index ), variable ) is not { } channel || (flags & ControllerFlags.Active) == 0 )
			return next;
		if ( (flags & ControllerFlags.Managed) != 0 && !idle.TryGetValue( index, out playback ) )
			return next;

		if ( NifCurve.Read( file, playback.Interpolator ) is { } curve && CreateTrack( curve, channel, playback ) is { } track )
			Tracks[channel] = track;
		return next;
	}

	static NifTrack CreateTrack( NifCurve curve, NifChannel channel, Playback playback )
	{
		float duration = playback.Stop - playback.Start;
		bool clamped = (playback.Flags & ControllerFlags.Clamp) != 0;
		if ( clamped || duration <= 0 || !float.IsFinite( duration ) || playback.Frequency <= 0 || !float.IsFinite( playback.Frequency + playback.Phase ) )
		{
			// It'll have long since ended, but what ends by disappearing is of more use as it was.
			var value = Convert( channel, curve.Evaluate( playback.Stop ) );
			bool disappears = channel == NifChannel.Alpha && value.x <= 0 || channel == NifChannel.AlphaThreshold && value.x >= 1;
			return clamped && disappears ? null : new NifTrack( channel, [value], 0, 0, false );
		}

		var samples = curve.Sample( playback.Start, playback.Stop ).Select( x => Convert( channel, x ) ).ToArray();
		return new NifTrack( channel, samples, playback.Frequency / duration, (playback.Phase - playback.Start) / duration, (playback.Flags & ControllerFlags.Reverse) != 0 );
	}

	/// <summary>To how materials store it.</summary>
	static Vector3 Convert( NifChannel channel, Vector3 value ) => channel switch
	{
		NifChannel.AlphaThreshold => value / 255,
		NifChannel.FalloffStart or NifChannel.FalloffStop => new Vector3( MathF.Cos( value.x * MathF.PI / 180 ) ),
		_ => value
	};

	static NifChannel? ChannelOf( string type, int variable ) => type switch
	{
		"BSEffectShaderPropertyFloatController" => variable switch
		{
			0 => NifChannel.EmissiveMultiple,
			1 => NifChannel.FalloffStart,
			2 => NifChannel.FalloffStop,
			3 => NifChannel.FalloffStartOpacity,
			4 => NifChannel.FalloffStopOpacity,
			5 => NifChannel.Alpha,
			6 => NifChannel.OffsetU,
			7 => NifChannel.ScaleU,
			8 => NifChannel.OffsetV,
			9 => NifChannel.ScaleV,
			_ => null
		},
		"BSEffectShaderPropertyColorController" => variable == 0 ? NifChannel.EmissiveColor : null,
		"BSLightingShaderPropertyFloatController" => variable switch
		{
			0 => NifChannel.RefractionStrength,
			8 => NifChannel.EnvironmentScale,
			9 => NifChannel.Glossiness,
			10 => NifChannel.SpecularStrength,
			11 => NifChannel.EmissiveMultiple,
			12 => NifChannel.Alpha,
			20 => NifChannel.OffsetU,
			21 => NifChannel.ScaleU,
			22 => NifChannel.OffsetV,
			23 => NifChannel.ScaleV,
			_ => null
		},
		"BSLightingShaderPropertyColorController" => variable switch
		{
			0 => NifChannel.SpecularColor,
			1 => NifChannel.EmissiveColor,
			_ => null
		},
		"BSNiAlphaPropertyTestRefController" => NifChannel.AlphaThreshold,
		_ => null
	};

	/// <summary>
	/// What a file's sequences have each controller do before anything happens.
	/// </summary>
	static Dictionary<int, Playback> ReadIdle( NifFile file )
	{
		int idle = -1, loop = -1;
		for ( int i = 0; i < file.BlockCount; i++ )
		{
			if ( file.TypeOf( i ) != "NiControllerSequence" )
				continue;

			// Which one plays depends on behaviors and scripts, but they're named much alike.
			var name = file.StringAt( file.Open( i ).Int32() );
			if ( idle < 0 && name.Contains( "Idle", StringComparison.OrdinalIgnoreCase ) ) idle = i;
			if ( loop < 0 && name.EndsWith( "Loop", StringComparison.OrdinalIgnoreCase ) ) loop = i;
		}
		return idle >= 0 ? ReadSequence( file, idle ) : loop >= 0 ? ReadSequence( file, loop ) : [];
	}

	static Dictionary<int, Playback> ReadSequence( NifFile file, int index )
	{
		const int blockSize = 29;
		const uint cycleReverse = 1, cycleClamp = 2;

		var reader = file.Open( index );
		reader.Int32(); // name
		int count = reader.Int32();
		reader.Int32(); // array growth
		if ( count < 0 || (long)count * blockSize > reader.Remaining )
			throw new InvalidDataException( "NIF sequence is outside its block." );

		var blocks = new (int Interpolator, int Controller)[count];
		for ( int i = 0; i < count; i++ )
		{
			blocks[i] = (reader.Int32(), reader.Int32());
			reader.Skip( blockSize - 8 ); // priority and names
		}

		reader.Skip( 8 ); // weight and text keys
		uint cycle = reader.UInt32();
		var flags = cycle switch { cycleReverse => ControllerFlags.Reverse, cycleClamp => ControllerFlags.Clamp, _ => default };
		float frequency = reader.Single();
		float start = reader.Single();
		float stop = reader.Single();

		var playbacks = new Dictionary<int, Playback>();
		foreach ( var (interpolator, controller) in blocks )
			playbacks[controller] = new Playback( interpolator, flags, frequency, 0, start, stop );
		return playbacks;
	}
}
