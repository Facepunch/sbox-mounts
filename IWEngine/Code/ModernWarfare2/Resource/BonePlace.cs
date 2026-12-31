using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

static class BonePlace
{
	/// <summary>Where a bone is when the model is at rest.</summary>
	public static Transform Place( this ZoneBone bone ) => new( new Vector3( bone.X, bone.Y, bone.Z ), new Rotation( bone.Qx, bone.Qy, bone.Qz, bone.Qw ).Normal );
	/// <summary>Where all bones of a model are at rest.</summary>
	public static BoneAt[] Places( this ZoneBone[] bones ) => bones.Select( x => new BoneAt( x.Name, x.Parent, x.Place() ) ).ToArray();
}
