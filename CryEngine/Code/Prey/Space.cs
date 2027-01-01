using Sandbox;
using Numerics = System.Numerics;

namespace Prey;

/// <summary>
/// From the game's space to s&amp;box's. The game's is in metres, with things facing along Y and X to their right; here
/// that's X, and Y to their left. Both have Z up and neither is a mirror of the other.
/// </summary>
internal static class Space
{
	/// <summary>One metre.</summary>
	public const float Metre = 39.37f;

	public static Vector3 Point( Numerics.Vector3 v ) => new Vector3( v.Y, -v.X, v.Z ) * Metre;
	public static Vector3 Direction( Numerics.Vector3 v ) => new( v.Y, -v.X, v.Z );
	public static Rotation Turn( Numerics.Quaternion q ) => new Rotation( q.Y, -q.X, q.Z, q.W ).Normal;
}
