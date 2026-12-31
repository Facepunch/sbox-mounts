using IWEngine.ModernWarfare2.Formats;
using Sandbox.Animation;

namespace IWEngine.ModernWarfare2;

/// <summary>Turns the game's animations into the engine's own.</summary>
static class AnimationRig
{
	/// <summary>Where each bone is relative to its parent in the bind pose.</summary>
	static Transform[] RestPose( ZoneBone[] bones )
	{
		var model = bones.Select( x => x.Place() ).ToArray();
		return bones.Select( ( x, i ) => x.Parent < 0 ? model[i] : model[x.Parent].ToLocal( model[i] ) ).ToArray();
	}

	/// <remarks>Movements are added to the bones' own offsets, which first-person models have different from their bind pose.</remarks>
	static IEnumerable<Transform[]> Frames( ZoneAnimation animation, AnimTrack[] tracks, ZoneBone[] bones, Transform[] rest )
	{
		var byName = new Dictionary<string, AnimTrack>( StringComparer.OrdinalIgnoreCase );
		foreach ( var track in tracks ) byName.TryAdd( track.Bone, track );
		var moved = bones.Select( x => byName.GetValueOrDefault( x.Name ) ).ToArray();

		for ( int frame = 0; frame <= animation.LastFrame; frame++ )
		{
			var pose = new Transform[bones.Length];
			for ( int i = 0; i < pose.Length; i++ ) pose[i] = moved[i] is { } track ? PoseOf( track, frame, bones[i], rest[i] ) : rest[i];
			yield return pose;
		}
	}

	/// <summary>Where an animation puts a bone, from its parent.</summary>
	public static Transform PoseOf( AnimTrack track, int frame, ZoneBone bone, Transform rest )
	{
		var (rotation, offset) = (track.RotationAt( frame ), track.OffsetAt( frame ));
		var from = track.Offset is null ? rest.Position : new Vector3( bone.Offset.X, bone.Offset.Y, bone.Offset.Z );
		return new( from + new Vector3( offset.X, offset.Y, offset.Z ), new Rotation( rotation.X, rotation.Y, rotation.Z, rotation.W ) );
	}

	/// <param name="mask">What to call a part of the body that moves by itself, and <paramref name="weights"/> which bones belong to it.</param>
	public static Skeleton BuildSkeleton( ZoneBone[] bones, string path, string mask = null, Dictionary<string, float> weights = null )
	{
		var builder = new SkeletonBuilder();
		var rest = RestPose( bones );
		for ( int i = 0; i < rest.Length; i++ ) builder.AddBone( bones[i].Name, rest[i], bones[i].Parent < 0 ? null : bones[bones[i].Parent].Name );
		if ( weights is { Count: > 0 } ) builder.AddBoneMask( mask, weights );
		return builder.Create( path );
	}

	public static Clip BuildClip( ZoneBone[] bones, string skeletonPath, ZoneAnimation animation, AnimTrack[] tracks, string path )
	{
		var skeleton = Skeleton.Load( skeletonPath );
		if ( !skeleton.IsValid() ) return null;

		// s&box may keep the bones in another order
		var order = skeleton.Bones.Select( x => Array.FindIndex( bones, b => b.Name == x.Name ) ).ToArray();
		if ( order.Contains( -1 ) ) return null;

		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = animation.FrameRate };
		foreach ( var frame in Frames( animation, tracks, bones, RestPose( bones ) ) ) builder.AddFrame( order.Select( x => frame[x] ).ToArray() );
		return builder.Create( path );
	}
}
