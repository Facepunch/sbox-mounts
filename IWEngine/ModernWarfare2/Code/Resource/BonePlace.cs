using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

static class BonePlace
{
	/// <summary>Where a bone is when the model is at rest.</summary>
	public static Transform Place( this ZoneBone bone ) => new( new Vector3( bone.X, bone.Y, bone.Z ), new Rotation( bone.Qx, bone.Qy, bone.Qz, bone.Qw ).Normal );
}
