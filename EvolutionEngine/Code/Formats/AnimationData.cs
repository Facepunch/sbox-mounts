using System;
using System.Buffers.Binary;

namespace EvolutionEngine.Formats;

/// <summary>
/// A skeletal animation. H. has its tracks and B. the poses. Rotations and positions are quantised to 6 bytes, and only the
/// keys that matter are stored, at times on a grid of 30 per second. Everything is in the game's space.
/// </summary>
internal sealed class AnimationData
{
	/// <summary>All keys are on this grid, in frames per second.</summary>
	public const float FrameRate = 30;

	const int AnimationType = 132;
	const int PoseSize = 40;

	/// <summary>How the keys of a file are stored.</summary>
	enum Packing : byte
	{
		/// <summary>A full pose for each key.</summary>
		None,
		/// <summary>Only what moves. Positions are relative to the bounds of all tracks.</summary>
		SharedBounds,
		/// <summary>Each track has its own bounds, and positions take 8 bytes.</summary>
		OwnBounds,
		/// <summary>As SharedBounds, but tracks can also have positions that are not quantised.</summary>
		Mixed
	}

	[Flags]
	enum TrackFlags : ushort
	{
		Position = 1,
		Rotation = 2,
		/// <summary>A number that is not part of the pose, such as a field of view.</summary>
		Value = 4,
		Scale = 8,
		/// <summary>A byte before the others. Emotes that swap models have these, so it may be whether the bone is visible.</summary>
		State = 16,
		/// <summary>The animation does not affect the bone.</summary>
		Unused = 32,
		/// <summary>The position as three floats.</summary>
		FullPosition = 64
	}

	readonly record struct Bounds( Vector3 Step, Vector3 Origin );

	readonly record struct Pose( Vector3 Position, Vector4 Rotation, Vector3 Scale );

	/// <summary>The rig that is animated. A file can animate several, for example a character and a camera.</summary>
	public string Rig { get; private init; }
	/// <summary>The bones that the tracks are for.</summary>
	public string[] TrackNames { get; private init; }
	/// <summary>The parent of each bone, or -1 for the root. In a few files it comes after its children.</summary>
	public int[] Parents { get; private init; }
	/// <summary>In seconds.</summary>
	public float Duration { get; private set; }
	/// <summary>How many frames to sample for the whole animation, including the first and last.</summary>
	public int FrameCount { get; private set; }
	/// <summary>
	/// How far the animation moves the character from start to end. The track of the root bone has this movement too, so take it out
	/// to play an animation in place.
	/// </summary>
	public Vector3 RootMotion { get; private init; }
	/// <summary>How far the animation turns the character, as a quaternion.</summary>
	public Vector4 RootRotation { get; private init; }

	Packing _packing;
	Bounds _positionBounds, _scaleBounds;
	Bounds[] _trackBounds;
	int _stride, _keyStart;
	float[] _times;
	byte[] _keys;
	Pose[] _poses;
	TrackFlags[] _flags;
	ushort[] _offsets;

	/// <summary>Reads the rig with the most bones, which is the character.</summary>
	public static AnimationData Read( ReadOnlySpan<byte> header, ReadOnlySpan<byte> body ) => ReadAll( header, body ).MaxBy( x => x.TrackNames.Length );

	/// <summary>Reads the animations of all rigs in a file.</summary>
	public static List<AnimationData> ReadAll( ReadOnlySpan<byte> header, ReadOnlySpan<byte> body )
	{
		var reader = new AssetReader( header );
		var data = new AssetReader( body );
		int type = (int)AssetHeader.Read( ref reader ).Type;
		if ( type != AnimationType ) throw new InvalidDataException( $"Type {type} is not an animation" );
		reader.String(); // source file
		reader.String(); // skeleton, which is rarely set
		reader.Skip( 86 );
		if ( reader.Count( 4 ) > 0 ) throw new NotSupportedException( "Streamed animations are not supported" );

		var animations = new List<AnimationData>();
		for ( int i = reader.Count( 48 ); i > 0; i-- ) ReadRig( ref reader, ref data, animations );
		for ( int i = reader.Count( 4 ); i > 0; i-- ) reader.String(); // messages of the game's importer
		if ( reader.Left != 0 || data.Left != 0 ) throw new InvalidDataException( $"Animation has {reader.Left} and {data.Left} bytes left" );
		if ( animations.Count == 0 ) throw new InvalidDataException( "Animation has no tracks" );
		return animations;
	}

	static void ReadRig( ref AssetReader reader, ref AssetReader data, List<AnimationData> animations )
	{
		var rig = reader.String();
		reader.Skip( 8 );
		var rootRotation = ReadVector4( ref reader );
		var rootMotion = ReadVector3( ref reader );
		reader.Skip( 4 );

		var names = new string[reader.Count( 8 )];
		var parents = new int[names.Length];
		for ( int i = 0; i < names.Length; i++ )
		{
			names[i] = reader.String();
			parents[i] = reader.UInt16();
			if ( i == 0 ) parents[i] = -1;
			reader.Skip( 2 ); // number of descendants
			if ( parents[i] >= names.Length || parents[i] == i ) throw new InvalidDataException( "Bone has a bad parent" );
		}

		var takes = new AnimationData[reader.Count( 92 )];
		for ( int i = 0; i < takes.Length; i++ )
		{
			reader.Skip( 8 );
			float rate = reader.Single();
			reader.Skip( 4 );
			reader.String();
			takes[i] = new()
			{
				Rig = rig,
				TrackNames = names,
				Parents = parents,
				RootMotion = rootMotion,
				RootRotation = rootRotation,
				Duration = rate > 0 ? 1 / rate : 0,
				_positionBounds = ReadBounds( ref reader ),
				_scaleBounds = ReadBounds( ref reader )
			};
			reader.Skip( 4 );
			takes[i]._stride = reader.Int32();
			takes[i]._keyStart = reader.Int32();
		}

		var packing = (Packing)reader.Byte();
		if ( packing > Packing.Mixed ) throw new NotSupportedException( $"Unknown animation packing {packing}" );
		reader.Skip( 17 );
		if ( reader.Int32() != 0 ) throw new NotSupportedException( "Streamed animations are not supported" );
		int swapCount = reader.Int32(), keySize = reader.Int32();
		var keyCounts = new int[takes.Length];
		var boundCounts = new int[takes.Length];
		for ( int i = 0; i < takes.Length; i++ )
		{
			for ( int j = 0; j < 3; j++ )
				if ( reader.Int32() != names.Length ) throw new InvalidDataException( "Track counts differ" );
			keyCounts[i] = reader.Int32();
			if ( packing == Packing.OwnBounds ) boundCounts[i] = reader.Int32();
			if ( boundCounts[i] != 0 && boundCounts[i] != names.Length ) throw new InvalidDataException( "Track counts differ" );
		}
		int fullPoses = reader.Int32(), otherPoses = reader.Int32();

		data.Skip( checked(swapCount * 8) ); // a time and an index each
		var keys = data.Bytes( keySize ).ToArray();
		for ( int i = 0; i < takes.Length; i++ )
		{
			takes[i]._packing = packing;
			takes[i]._keys = keys;
			takes[i].ReadTracks( ref data, keyCounts[i], boundCounts[i] );
		}

		if ( packing == Packing.None )
		{
			if ( takes.Length != 1 || fullPoses != (long)takes[0]._times.Length * names.Length ) throw new InvalidDataException( "Animation has the wrong number of poses" );
			takes[0]._poses = ReadPoses( ref data, fullPoses );
		}
		else data.Skip( checked(fullPoses * PoseSize) );
		data.Skip( checked(otherPoses * PoseSize) );
		animations.AddRange( takes );
	}

	void ReadTracks( ref AssetReader data, int keyCount, int boundCount )
	{
		int count = TrackNames.Length;
		_poses = ReadPoses( ref data, count );
		_flags = new TrackFlags[count];
		_offsets = new ushort[count];
		for ( int i = 0; i < count; i++ ) _flags[i] = (TrackFlags)data.UInt16();
		for ( int i = 0; i < count; i++ ) _offsets[i] = data.UInt16();
		_times = new float[data.Left / 4 >= keyCount && keyCount >= 0 ? keyCount : throw new InvalidDataException( "Bad key count" )];
		for ( int i = 0; i < keyCount; i++ ) _times[i] = data.Single();
		_trackBounds = new Bounds[boundCount];
		for ( int i = 0; i < boundCount; i++ ) _trackBounds[i] = ReadBounds( ref data );
		FrameCount = keyCount > 1 ? (int)MathF.Round( Duration * FrameRate ) + 1 : 1;

		if ( _packing == Packing.None || keyCount == 0 ) return;
		for ( int i = 0; i < count; i++ )
		{
			int size = 0;
			if ( (_flags[i] & TrackFlags.Position) != 0 ) size += _packing == Packing.OwnBounds ? 8 : 6;
			if ( (_flags[i] & TrackFlags.Rotation) != 0 ) size += 6;
			if ( (_flags[i] & TrackFlags.Value) != 0 ) size += 4;
			if ( (_flags[i] & TrackFlags.Scale) != 0 ) size += 6;
			if ( (_flags[i] & TrackFlags.State) != 0 ) size += 1;
			if ( (_flags[i] & TrackFlags.FullPosition) != 0 ) size += 12;
			if ( _offsets[i] + size > _stride ) throw new InvalidDataException( "Track does not fit in its key" );
			if ( _packing == Packing.OwnBounds && boundCount == 0 && (_flags[i] & TrackFlags.Position) != 0 ) throw new InvalidDataException( "Track has no bounds" );
		}
		if ( _keyStart < 0 || _keyStart + (long)_stride * keyCount > _keys.Length ) throw new InvalidDataException( "Animation has too few keys" );
	}

	/// <summary>Whether the animation sets the bone. If not, the bone should stay in the model's own pose.</summary>
	public bool Affects( int track ) => (_flags[track] & TrackFlags.Unused) == 0;

	/// <summary>Whether the bone's position or rotation changes during the animation.</summary>
	public bool IsMoving( int track ) => _packing == Packing.None || (_flags[track] & (TrackFlags.Position | TrackFlags.FullPosition | TrackFlags.Rotation)) != 0;

	/// <summary>A bone's position in metres, rotation as a quaternion and scale, relative to its parent.</summary>
	public void Sample( int track, int frame, out Vector3 position, out Vector4 rotation, out Vector3 scale )
	{
		int next = 0;
		float time = FrameCount > 1 ? Math.Clamp( frame / (FrameCount - 1f), 0, 1 ) : 0;
		while ( next < _times.Length && _times[next] < time ) next++;
		if ( next >= _times.Length ) next = Math.Max( 0, _times.Length - 1 );
		var pose = ReadKey( track, next );
		// Frames between two keys were left out because a straight line is close enough.
		if ( next > 0 && _times[next] > time )
		{
			float amount = (time - _times[next - 1]) / (_times[next] - _times[next - 1]);
			pose = Blend( ReadKey( track, next - 1 ), pose, amount );
		}
		(position, rotation, scale) = (pose.Position, pose.Rotation, pose.Scale);
	}

	Pose ReadKey( int track, int key )
	{
		if ( _packing == Packing.None ) return _poses[_times.Length > 0 ? key * TrackNames.Length + track : track];
		var (position, rotation, scale) = _poses[track];
		var flags = _flags[track];
		if ( _times.Length == 0 || flags == 0 ) return _poses[track];

		var src = _keys.AsSpan( _keyStart + key * _stride + _offsets[track] );
		if ( (flags & TrackFlags.State) != 0 ) src = src[1..];
		if ( (flags & TrackFlags.Position) != 0 )
		{
			position = _packing == Packing.OwnBounds ? UnpackLong( src, _trackBounds[track] ) : Unpack( src, _positionBounds );
			src = src[(_packing == Packing.OwnBounds ? 8 : 6)..];
		}
		if ( (flags & TrackFlags.FullPosition) != 0 )
		{
			position = new( BinaryPrimitives.ReadSingleLittleEndian( src ), BinaryPrimitives.ReadSingleLittleEndian( src[4..] ), BinaryPrimitives.ReadSingleLittleEndian( src[8..] ) );
			src = src[12..];
		}
		if ( (flags & TrackFlags.Rotation) != 0 )
		{
			rotation = ReadRotation( src );
			src = src[6..];
		}
		if ( (flags & TrackFlags.Value) != 0 ) src = src[4..];
		if ( (flags & TrackFlags.Scale) != 0 ) scale = Unpack( src, _scaleBounds );
		return new( position, rotation, scale );
	}

	/// <summary>Reads the three smallest components, with 15 bits each. The lowest two bits tell which one is missing.</summary>
	static Vector4 ReadRotation( ReadOnlySpan<byte> src )
	{
		int first = BinaryPrimitives.ReadUInt16LittleEndian( src );
		int second = BinaryPrimitives.ReadUInt16LittleEndian( src[2..] );
		int third = BinaryPrimitives.ReadUInt16LittleEndian( src[4..] );
		// The largest value a second largest component can have is the square root of a half.
		static float Component( int bits ) => (bits - 0x4000) * (0.70710678f / 0x4000);
		float a = Component( second & 0x7FFF ), b = Component( first >> 1 ), c = Component( (first & 1) << 14 | third >> 2 );
		float largest = MathF.Sqrt( MathF.Max( 0, 1 - a * a - b * b - c * c ) );
		return (third & 3) switch
		{
			0 => new Vector4( largest, a, b, c ),
			1 => new Vector4( a, largest, b, c ),
			2 => new Vector4( a, b, largest, c ),
			_ => new Vector4( a, b, c, largest )
		};
	}

	static Vector3 Unpack( ReadOnlySpan<byte> src, Bounds bounds ) => new(
		BinaryPrimitives.ReadInt16LittleEndian( src ) * bounds.Step.x + bounds.Origin.x,
		BinaryPrimitives.ReadInt16LittleEndian( src[2..] ) * bounds.Step.y + bounds.Origin.y,
		BinaryPrimitives.ReadInt16LittleEndian( src[4..] ) * bounds.Step.z + bounds.Origin.z );

	/// <summary>Reads x, y and z with 22, 20 and 22 bits.</summary>
	static Vector3 UnpackLong( ReadOnlySpan<byte> src, Bounds bounds )
	{
		ulong bits = BinaryPrimitives.ReadUInt64LittleEndian( src );
		return new( (bits >> 42) * bounds.Step.x + bounds.Origin.x, (bits >> 22 & 0xFFFFF) * bounds.Step.y + bounds.Origin.y, (bits & 0x3FFFFF) * bounds.Step.z + bounds.Origin.z );
	}

	static Pose Blend( Pose a, Pose b, float amount )
	{
		static Vector3 Mix( Vector3 a, Vector3 b, float amount ) => new( a.x + (b.x - a.x) * amount, a.y + (b.y - a.y) * amount, a.z + (b.z - a.z) * amount );
		var (from, to) = (a.Rotation, b.Rotation);
		// A quaternion and its negative are the same rotation, so blend along the shorter way.
		float sign = from.x * to.x + from.y * to.y + from.z * to.z + from.w * to.w < 0 ? -1 : 1;
		float x = from.x + (to.x * sign - from.x) * amount, y = from.y + (to.y * sign - from.y) * amount;
		float z = from.z + (to.z * sign - from.z) * amount, w = from.w + (to.w * sign - from.w) * amount;
		float length = MathF.Sqrt( x * x + y * y + z * z + w * w );
		return new( Mix( a.Position, b.Position, amount ), new Vector4( x / length, y / length, z / length, w / length ), Mix( a.Scale, b.Scale, amount ) );
	}

	static Pose[] ReadPoses( ref AssetReader data, int count )
	{
		var poses = new Pose[count <= data.Left / PoseSize ? count : throw new InvalidDataException( "Animation has too few poses" )];
		for ( int i = 0; i < count; i++ )
		{
			var rotation = ReadVector4( ref data );
			var position = ReadVector3( ref data );
			data.Skip( 4 );
			// Bones that are hidden by scaling them down sometimes have no valid rotation.
			if ( float.IsNaN( rotation.x + rotation.y + rotation.z + rotation.w ) ) rotation = new( 0, 0, 0, 1 );
			poses[i] = new( position, rotation, ReadScale( ref data ) );
		}
		return poses;
	}

	static Bounds ReadBounds( ref AssetReader reader )
	{
		var step = ReadVector3( ref reader );
		reader.Skip( 4 );
		var origin = ReadVector3( ref reader );
		reader.Skip( 4 );
		return new( step, origin );
	}

	static Vector3 ReadScale( ref AssetReader reader )
	{
		var src = reader.Bytes( 8 );
		return new( (float)BinaryPrimitives.ReadHalfLittleEndian( src ), (float)BinaryPrimitives.ReadHalfLittleEndian( src[2..] ), (float)BinaryPrimitives.ReadHalfLittleEndian( src[4..] ) );
	}

	static Vector3 ReadVector3( ref AssetReader reader ) => new( reader.Single(), reader.Single(), reader.Single() );

	static Vector4 ReadVector4( ref AssetReader reader ) => new( reader.Single(), reader.Single(), reader.Single(), reader.Single() );
}
