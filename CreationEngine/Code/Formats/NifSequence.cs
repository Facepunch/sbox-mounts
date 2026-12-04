namespace CreationEngine.Formats;

/// <summary>
/// What a sequence has one of a file's controllers do.
/// </summary>
/// <param name="Interpolator">The block that has what it does.</param>
/// <param name="Controller">The controller's block.</param>
/// <param name="Node">The name of what it's on.</param>
/// <param name="Type">The controller's type.</param>
public readonly record struct NifSequenceBlock( int Interpolator, int Controller, string Node, string Type );

/// <summary>
/// An animation of several parts of a file at once.
/// </summary>
public sealed class NifSequence
{
	const int BlockSize = 29;

	public string Name { get; }
	public IReadOnlyList<NifSequenceBlock> Blocks { get; }
	public uint Cycle { get; }
	public float Frequency { get; }
	public float Start { get; }
	public float Stop { get; }

	/// <summary>What happens at some times during it.</summary>
	public IReadOnlyList<(float Time, string Text)> TextKeys { get; } = [];

	/// <summary>How long it takes, in seconds.</summary>
	public float Duration => Frequency > 0 && Stop > Start ? (Stop - Start) / Frequency : 0;

	public NifSequence( NifFile file, int index )
	{
		var reader = file.Open( index );
		Name = file.StringAt( reader.Int32() );
		int count = reader.Int32();
		reader.Int32(); // array growth
		if ( count < 0 || (long)count * BlockSize > reader.Remaining )
			throw new InvalidDataException( "NIF sequence is outside its block." );

		var blocks = new NifSequenceBlock[count];
		for ( int i = 0; i < count; i++ )
		{
			int interpolator = reader.Int32(), controller = reader.Int32();
			reader.Byte(); // priority
			var node = file.StringAt( reader.Int32() );
			reader.Int32(); // property type
			blocks[i] = new NifSequenceBlock( interpolator, controller, node, file.StringAt( reader.Int32() ) );
			reader.Skip( 8 ); // controller and interpolator IDs
		}
		Blocks = blocks;

		reader.Single(); // weight
		int textKeys = reader.Int32();
		Cycle = reader.UInt32();
		Frequency = reader.Single();
		Start = reader.Single();
		Stop = reader.Single();

		if ( file.TypeOf( textKeys ) == "NiTextKeyExtraData" )
			TextKeys = ReadTextKeys( file, textKeys );
	}

	static (float, string)[] ReadTextKeys( NifFile file, int index )
	{
		var reader = file.Open( index );
		reader.Int32(); // name
		var keys = new (float, string)[reader.Count( 8 )];
		for ( int i = 0; i < keys.Length; i++ )
			keys[i] = (reader.Single(), file.StringAt( reader.Int32() ).Trim());
		return keys;
	}

	public static IEnumerable<NifSequence> ReadAll( NifFile file ) =>
		Enumerable.Range( 0, file.BlockCount ).Where( x => file.TypeOf( x ) == "NiControllerSequence" ).Select( x => new NifSequence( file, x ) );
}

/// <summary>
/// How a node moves during a sequence. What doesn't change is left as it is in the node.
/// </summary>
public sealed class NifMotion
{
	const uint XyzRotation = 4;

	// Gamebryo's marker for a value that isn't there.
	const float NoValue = -3.4e38f;

	readonly NifTransform rest;
	readonly NifCurve translation, scale;
	readonly NifCurve[] angles;
	readonly NifTransform? rotation;

	/// <param name="file">The file it's in.</param>
	/// <param name="interpolator">The block that has how it moves.</param>
	/// <param name="rest">Where the node is.</param>
	public NifMotion( NifFile file, int interpolator, NifTransform rest )
	{
		this.rest = rest;
		if ( file.TypeOf( interpolator ) != "NiTransformInterpolator" )
			return;

		var reader = file.Open( interpolator );
		var position = reader.Vector3();
		float w = reader.Single(), x = reader.Single(), y = reader.Single(), z = reader.Single();
		float size = reader.Single();
		if ( position.x > NoValue ) translation = NifCurve.Constant( position );
		if ( w > NoValue ) rotation = NifTransform.FromQuaternion( x, y, z, w, default );
		if ( size > NoValue ) scale = NifCurve.Constant( new Vector3( size ) );

		int data = reader.Int32();
		if ( file.TypeOf( data ) != "NiTransformData" )
			return;

		reader = file.Open( data );
		if ( reader.Int32() > 0 )
		{
			// The others are quaternions, which no door has.
			if ( reader.UInt32() != XyzRotation )
				throw new InvalidDataException( "NIF has an unknown type of rotation." );
			angles = new NifCurve[3];
			for ( int i = 0; i < angles.Length; i++ )
				angles[i] = NifCurve.ReadKeys( ref reader, false );
		}
		translation = NifCurve.ReadKeys( ref reader, true ) ?? translation;
		scale = NifCurve.ReadKeys( ref reader, false ) ?? scale;
	}

	/// <summary>Where the node is at some time.</summary>
	public NifTransform At( float time )
	{
		var turned = rotation ?? rest;
		if ( angles is not null )
		{
			float Angle( int axis ) => angles[axis]?.Evaluate( time ).x ?? 0;
			turned = Turn( 0, Angle( 0 ) ).Combine( Turn( 1, Angle( 1 ) ) ).Combine( Turn( 2, Angle( 2 ) ) );
		}
		return turned with { Translation = translation?.Evaluate( time ) ?? rest.Translation, Scale = scale?.Evaluate( time ).x ?? rest.Scale };
	}

	/// <summary>A rotation around an axis, in radians.</summary>
	static NifTransform Turn( int axis, float angle )
	{
		float half = MathF.Sin( angle / 2 );
		return NifTransform.FromQuaternion( axis == 0 ? half : 0, axis == 1 ? half : 0, axis == 2 ? half : 0, MathF.Cos( angle / 2 ), default );
	}
}
