namespace CreationEngine;

/// <summary>
/// Conversions from Skyrim's space, which faces +Y with +X to the right.
/// </summary>
static class Units
{
	/// <summary>Skyrim has 64 units to a yard.</summary>
	public const float Scale = 36f / 64f;

	public static Vector3 ToDirection( Vector3 v ) => new( v.y, -v.x, v.z );
	public static Vector3 ToPosition( Vector3 v ) => ToDirection( v ) * Scale;

	/// <summary>From clockwise angles in radians, which turn around Z first, then Y, then X.</summary>
	public static Rotation ToRotation( Vector3 angles ) =>
		Rotation.FromAxis( Vector3.Right, -angles.x.RadianToDegree() )
		* Rotation.FromAxis( Vector3.Forward, -angles.y.RadianToDegree() )
		* Rotation.FromAxis( Vector3.Up, -angles.z.RadianToDegree() );
}
