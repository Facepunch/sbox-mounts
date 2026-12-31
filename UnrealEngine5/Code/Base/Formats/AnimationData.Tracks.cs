namespace UnrealEngine5;

internal sealed partial class AnimationData
{
	enum Format { Raw, Float96, Fixed48, Interval32 }

	// One channel may keep every frame, a uniform subset, or explicit frame indices.
	// Decode the retained keys once and interpolate in local space when baking the clip.
	readonly record struct Channel( Vector3[] Keys, int[] Times )
	{
		public (int Index, float Weight) Sample( float frame, int last )
		{
			if ( Keys.Length == 1 || last == 0 ) return (0, 0);
			if ( Times is null )
			{
				float key = MathF.Min( frame * (Keys.Length - 1) / last, Keys.Length - 1 );
				return ((int)key, key - (int)key);
			}
			int index = Array.BinarySearch( Times, (int)frame );
			int next = index < 0 ? ~index : index + 1;
			if ( next == 0 ) return (0, 0);
			if ( next == Times.Length ) return (next - 1, 0);
			int t = Times[next - 1];
			return (next - 1, (frame - t) / (Times[next] - t));
		}

		public Vector3 Vector( float frame, int last, Vector3 fallback )
		{
			if ( Keys is null ) return fallback;
			var (i, t) = Sample( frame, last );
			return t == 0 ? Keys[i] : Vector3.Lerp( Keys[i], Keys[i + 1], t );
		}

		public Rotation Orientation( float frame, int last )
		{
			if ( Keys is null ) return Rotation.Identity;
			var (i, t) = Sample( frame, last );
			var a = Quaternion( Keys[i] );
			return t == 0 ? a : Rotation.Slerp( a, Quaternion( Keys[i + 1] ), t );
		}

		static Rotation Quaternion( Vector3 v ) =>
			new Rotation( -v.x, v.y, -v.z, MathF.Sqrt( MathF.Max( 0, 1 - v.LengthSquared ) ) ).Normal;
	}

	Channel ReadChannel( int[] table, int index, byte format, bool orientation = false )
	{
		if ( table.Length == 0 ) return default;
		if ( encoding != 2 ) index *= 2;
		int offset = table[index];
		if ( offset == -1 ) return default;
		var r = stream.At( offset );
		int start = r.Position;
		int count, mask = 7;
		bool timed = encoding == 1;
		if ( encoding == 2 )
		{
			int header = r.Int32();
			count = header & 0xffffff;
			format = (byte)(header >>> 28);
			mask = (header >> 24) & 7;
			if ( (Format)format == Format.Float96 && (orientation || mask == 0) ) mask = 7;
			timed = (header & (1 << 27)) != 0;
		}
		else
		{
			count = table[index + 1];
			if ( count == 1 ) format = (byte)Format.Float96;
		}

		if ( count <= 0 || count > Frames ) throw new InvalidDataException( "Invalid key count." );
		var min = Vector3.Zero;
		var range = Vector3.Zero;
		if ( (Format)format == Format.Interval32 )
		{
			for ( int i = 0; i < 3; i++ )
			{
				if ( (mask & (1 << i)) == 0 ) continue;
				min[i] = r.Float();
				range[i] = r.Float();
			}
		}

		var keys = new Vector3[count];
		for ( int i = 0; i < count; i++ )
		{
			switch ( (Format)format )
			{
				case Format.Raw:
				case Format.Float96:
					keys[i] = new Vector3( (mask & 1) != 0 ? r.Float() : 0, (mask & 2) != 0 ? r.Float() : 0, (mask & 4) != 0 ? r.Float() : 0 );
					break;
				case Format.Fixed48:
					// Per-track vectors use seven integer bits, quaternions are signed normalized.
					int bias = orientation ? 32767 : 255;
					keys[i] = new Vector3( (mask & 1) != 0 ? r.UInt16() - bias : 0, (mask & 2) != 0 ? r.UInt16() - bias : 0,
						(mask & 4) != 0 ? r.UInt16() - bias : 0 ) / (orientation ? 32767f : 1f);
					break;
				case Format.Interval32:
					int bits = r.Int32();
					var value = new Vector3( (bits & 1023) / 511f, ((bits >> 10) & 2047) / 1023f, (bits >>> 21) / 1023f ) - Vector3.One;
					if ( orientation ) value = new( value.z, value.y, value.x );
					keys[i] = min + range * value;
					break;
				default: throw new NotSupportedException( $"Animation compression format {format}." );
			}
		}

		if ( !timed || count == 1 ) return new( keys, null );
		r.Take( (start - r.Position) & 3 );
		var times = new int[count];
		for ( int i = 0; i < count; i++ )
		{
			times[i] = Frames < 256 ? r.Byte() : r.UInt16();
			if ( times[i] >= Frames || (i > 0 && times[i] <= times[i - 1]) ) throw new InvalidDataException( "Invalid key times." );
		}
		return new( keys, times );
	}

	readonly record struct Track( int Bone, Channel Position, Channel Rotation, Channel Scale );

	// The s&box model bind pose has inherited scale baked into the offsets.
	// Keep the clip in that same space and express animated scale relative to bind.
	public sealed class Sampler
	{
		readonly AnimationData clip;
		readonly SkeletonData rig;
		readonly List<Track> tracks;

		public Sampler( AnimationData clip, SkeletonData rig )
		{
			this.clip = clip;
			this.rig = rig;
			tracks = new( clip.bones.Length );
			for ( int i = 0; i < clip.bones.Length; i++ )
			{
				int bone = clip.bones[i];
				// Virtual IK targets follow the raw bones. They have no render weights.
				if ( (uint)bone >= rig.Bones.Length + rig.VirtualBoneCount ) throw new InvalidDataException( "Invalid animation bone." );
				if ( bone >= rig.Bones.Length ) continue;
				tracks.Add( new( bone,
					clip.ReadChannel( clip.offsets, i * 2, clip.translation ),
					clip.ReadChannel( clip.offsets, i * 2 + 1, clip.rotation, true ),
					clip.ReadChannel( clip.scales, i, clip.scale ) ) );
			}
		}

		public Transform[] CreatePose()
		{
			var pose = new Transform[rig.Bones.Length];
			if ( clip.Additive == 0 ) rig.Local.CopyTo( pose, 0 );
			else Array.Fill( pose, Transform.Zero.WithScale( 0f ) );
			return pose;
		}

		public void Sample( Transform[] pose, float frame )
		{
			foreach ( var track in tracks )
				pose[track.Bone] = Read( track, frame );
		}

		Transform Read( Track track, float frame )
		{
			bool additive = clip.Additive != 0;
			int bone = track.Bone;
			int last = clip.Frames - 1;
			var parent = rig.Bones[bone].Parent;
			var inherited = parent < 0 ? Vector3.One : rig.Bones[parent].Pose.Scale;
			var position = track.Position.Vector( frame, last, Vector3.Zero );
			position = new Vector3( position.x, -position.y, position.z ) * inherited / 2.54f;
			if ( rig.TranslationModes[bone] == 1 )
				position = additive ? Vector3.Zero : rig.Local[bone].Position;
			var rotation = track.Rotation.Orientation( frame, last );
			var scale = track.Scale.Vector( frame, last, additive ? Vector3.Zero : Vector3.One );
			if ( !additive ) scale *= inherited / rig.Bones[bone].Pose.Scale;
			return new Transform( position, rotation, (scale.x + scale.y + scale.z) / 3f );
		}
	}
}
