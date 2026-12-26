using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>From the files' own numbers to those of the engine.</summary>
static class Places
{
	public static Vector3 ToVector( this Vec3 v ) => new( v.X, v.Y, v.Z );
	public static Rotation ToRotation( this Quat q ) => new( q.X, q.Y, q.Z, q.W );
	public static Transform ToTransform( this BoneSpot spot ) => new( spot.Position.ToVector(), spot.Rotation.ToRotation().Normal );
	/// <summary>Angles in the order that the game writes them.</summary>
	public static Rotation ToTurn( this Vec3 v ) => Rotation.From( v.X, v.Y, v.Z );

	/// <summary>
	/// The game multiplies pictures with light the way both are on a screen. The engine does it with real amounts of
	/// light, and gets the same result when the light is turned into those as well.
	/// </summary>
	public static float Linear( float value ) => MathF.Pow( MathF.Max( 0, value ), 2.2f );
	public static Color Linear( Vec3 v ) => new( Linear( v.X ), Linear( v.Y ), Linear( v.Z ) );
}
