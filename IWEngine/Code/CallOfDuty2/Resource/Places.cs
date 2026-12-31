using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>From the files' own numbers to those of the engine.</summary>
static class PlacesOf
{
	public static Vector3 ToVector( this Vec3 v ) => new( v.X, v.Y, v.Z );
	public static Rotation ToRotation( this Quat q ) => new( q.X, q.Y, q.Z, q.W );
	public static Transform ToTransform( this BoneSpot spot ) => new( spot.Position.ToVector(), spot.Rotation.ToRotation().Normal );
	/// <summary>Where all bones of a model are at rest.</summary>
	public static BoneAt[] Places( this GameBone[] bones )
	{
		var spots = BoneSpot.Of( bones );
		return bones.Select( ( x, i ) => new BoneAt( x.Name, x.Parent, spots[i].ToTransform() ) ).ToArray();
	}
	/// <summary>Angles in the order that the game writes them.</summary>
	public static Rotation ToTurn( this Vec3 v ) => Rotation.From( v.X, v.Y, v.Z );

	public static Color Linear( Vec3 v ) => new( RealLight.Linear( v.X ), RealLight.Linear( v.Y ), RealLight.Linear( v.Z ) );
}
