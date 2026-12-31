using System;
using Numerics = System.Numerics;

namespace FromSoftware;

sealed record HavokSkeleton( string[] Names, int[] Parents, (Numerics.Vector3 Position, Numerics.Quaternion Rotation)[] Pose )
{
	/// <summary>The number each bone has in the file, which animations go by, or null if none was moved.</summary>
	public int[] Numbers { get; private init; }

	/// <summary>Where the bones were when the model was hung on them, if that is known. For many creatures it is not the pose above.</summary>
	public Transform[] Bind { get; init; }

	const int MostBones = 4096;

	public int NumberOf( int bone ) => Numbers?[bone] ?? bone;

	/// <summary>The same with its bones in another order. Parents still have to come before their children.</summary>
	public HavokSkeleton Arrange( int[] order )
	{
		var places = new int[order.Length];
		for ( var i = 0; i < order.Length; i++ ) places[order[i]] = i;
		return new( [.. order.Select( x => Names[x] )], [.. order.Select( x => Parents[x] < 0 ? -1 : places[Parents[x]] )], [.. order.Select( x => Pose[x] )] ) { Numbers = [.. order.Select( NumberOf )] };
	}

	/// <summary>The bones of a model, for those that have no skeleton of their own.</summary>
	public static HavokSkeleton Of( Flver model )
	{
		var bind = model.Bones.Select( x => Numerics.Matrix4x4.Decompose( x.World, out _, out var rotation, out var position ) ? new Transform( Space.Position( position ), Space.Rotation( rotation ) ) : Transform.Zero ).ToArray();
		return new( [.. model.Bones.Select( x => x.Name )], [.. model.Bones.Select( ( x, i ) => x.Parent < i ? x.Parent : -1 )], new (Numerics.Vector3, Numerics.Quaternion)[bind.Length] ) { Bind = bind };
	}

	public static HavokSkeleton Read( byte[] bytes )
	{
		using var file = new HavokFile( bytes );
		var skeleton = file.Single( "hkaSkeleton" ).Offset;
		var parents = file.Follow( skeleton + 24 );
		var bones = file.Follow( skeleton + 40 );
		var pose = file.Follow( skeleton + 56 );

		var count = bones.Count;
		if ( count is < 1 or > MostBones ) throw new InvalidDataException( $"Invalid number of Havok bones {count}" );
		if ( parents.Count != count || pose.Count != count ) throw new InvalidDataException( "Inconsistent Havok skeleton" );

		var result = new HavokSkeleton( new string[count], new int[count], new (Numerics.Vector3, Numerics.Quaternion)[count] );
		for ( var i = 0; i < count; i++ )
		{
			result.Names[i] = file.Text( bones.Offset + i * 16L );
			result.Parents[i] = file.Int16( parents.Offset + i * 2L );
			if ( result.Parents[i] >= i ) throw new InvalidDataException( "Havok bone comes before its parent" );

			var at = pose.Offset + i * 48L;
			result.Pose[i] = (file.Vector3( at ), new( file.Vector3( at + 16 ), file.Float( at + 28 ) ));
		}

		return result;
	}
}

/// <summary>
/// A spline-compressed animation, sampled at every frame. Transforms are relative to the parent bone.
/// </summary>
sealed class HavokAnimation
{
	/// <summary>Bones times frames, more than any animation should need.</summary>
	const int MostPoses = 1 << 24;

	public (Numerics.Vector3 Position, Numerics.Quaternion Rotation)[][] Frames { get; private init; }

	/// <summary>The bone each track moves.</summary>
	public int[] TrackBones { get; private init; }

	public static HavokAnimation Read( byte[] bytes )
	{
		using var file = new HavokFile( bytes );
		var animation = file.Single( "hkaSplineCompressedAnimation" ).Offset;
		int tracks = file.Int32( animation + 24 ), frames = file.Int32( animation + 56 ), blocks = file.Int32( animation + 60 );
		int blockFrames = file.Int32( animation + 64 ), maskSize = file.Int32( animation + 68 );
		if ( tracks is < 1 or > 4096 || frames is < 1 or > 1 << 16 || blockFrames < 2 || blocks < 1 || maskSize < tracks * 4 || (long)tracks * frames > MostPoses )
			throw new InvalidDataException( "Invalid Havok animation" );

		var offsets = file.Follow( animation + 88 );
		var data = file.Follow( animation + 152 );
		if ( offsets.Count < blocks ) throw new InvalidDataException( "Missing Havok animation blocks" );

		var result = new (Numerics.Vector3, Numerics.Quaternion)[frames][];
		for ( var block = 0; block < blocks; block++ )
		{
			// Neighbouring blocks share a frame
			var first = block * (blockFrames - 1);
			var last = Math.Min( first + blockFrames, frames );
			for ( var i = first; i < last; i++ ) result[i] = new (Numerics.Vector3, Numerics.Quaternion)[tracks];

			long start = file.Int32( offsets.Offset + block * 4L );
			var reader = new BlockReader( file.Bytes( data.Offset + start, data.Count - start ).ToArray(), maskSize );
			for ( var track = 0; track < tracks; track++ )
			{
				var (position, rotation) = reader.ReadTrack( track );
				for ( var i = first; i < last; i++ )
				{
					var p = position.Sample( i - first );
					var r = rotation.Sample( i - first );
					result[i][track] = (new Vector3( p.x, p.y, p.z ), Unit( new( r.x, r.y, r.z, r.w ) ));
				}
			}
		}

		if ( result.Any( x => x is null ) ) throw new InvalidDataException( "Havok animation is missing frames" );

		var bones = file.Follow( file.Single( "hkaAnimationBinding" ).Offset + 32 );
		return new HavokAnimation
		{
			Frames = result,
			TrackBones = Enumerable.Range( 0, tracks ).Select( i => bones.Count > i ? file.Int16( bones.Offset + i * 2L ) : i ).ToArray()
		};
	}

	/// <summary>A rotation without a length would become one that is no number, and take the whole limb with it.</summary>
	static Numerics.Quaternion Unit( Numerics.Quaternion rotation ) =>
		rotation.LengthSquared() is > 1e-6f and < float.PositiveInfinity ? Numerics.Quaternion.Normalize( rotation ) : Numerics.Quaternion.Identity;
}
