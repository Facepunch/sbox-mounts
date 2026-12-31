using System;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>
/// Converts from the game's space (metres, left-handed, Y up, characters facing -Z) to
/// s&amp;box's (inches, right-handed, Z up, facing +X). The conversion mirrors, so triangle winding flips.
/// </summary>
static class Space
{
	public const float Scale = 39.37f;

	public static Vector3 Direction( Numerics.Vector3 v ) => new( -v.Z, v.X, v.Y );
	public static Vector3 Position( Numerics.Vector3 v ) => Direction( v ) * Scale;
	public static Rotation Rotation( Numerics.Quaternion q ) => new( q.Z, -q.X, -q.Y, q.W );

	/// <summary>The game applies Euler angles in X, Z, Y order.</summary>
	public static Numerics.Quaternion Euler( Numerics.Vector3 radians ) =>
		Numerics.Quaternion.CreateFromAxisAngle( Numerics.Vector3.UnitY, radians.Y )
		* Numerics.Quaternion.CreateFromAxisAngle( Numerics.Vector3.UnitZ, radians.Z )
		* Numerics.Quaternion.CreateFromAxisAngle( Numerics.Vector3.UnitX, radians.X );

	public static Numerics.Matrix4x4 Matrix( Numerics.Vector3 position, Numerics.Quaternion rotation, Numerics.Vector3 scale ) =>
		Numerics.Matrix4x4.CreateScale( scale )
		* Numerics.Matrix4x4.CreateFromQuaternion( rotation )
		* Numerics.Matrix4x4.CreateTranslation( position );
}
