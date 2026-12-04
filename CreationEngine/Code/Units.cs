using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Conversions from a game's space, which faces +Y with +X to the right.
/// </summary>
/// <param name="scale">Inches in one of the game's units.</param>
public sealed class Units( float scale )
{
	/// <summary>For the games that have 64 units to a yard.</summary>
	public static readonly Units Yards = new( 36f / 64f );

	/// <summary>For the games whose units are meters.</summary>
	public static readonly Units Meters = new( 1 / 0.0254f );

	public float Scale => scale;

	public static Vector3 ToDirection( Vector3 v ) => new( v.y, -v.x, v.z );
	public Vector3 ToPosition( Vector3 v ) => ToDirection( v ) * Scale;

	/// <summary>What the game's space is turned by.</summary>
	public static readonly Rotation Facing = Rotation.FromYaw( -90 );

	/// <summary>For what's attached to a bone, whose own axes are left as they are.</summary>
	public Transform ToTransform( NifTransform t )
	{
		Vector3 x = t.X.Normal, y = t.Y.Normal, z = t.Z.Normal;
		var rotation = new Rotation(
			MathF.CopySign( MathF.Sqrt( MathF.Max( 1 + x.x - y.y - z.z, 0 ) ) / 2, y.z - z.y ),
			MathF.CopySign( MathF.Sqrt( MathF.Max( 1 - x.x + y.y - z.z, 0 ) ) / 2, z.x - x.z ),
			MathF.CopySign( MathF.Sqrt( MathF.Max( 1 - x.x - y.y + z.z, 0 ) ) / 2, x.y - y.x ),
			MathF.Sqrt( MathF.Max( 1 + x.x + y.y + z.z, 0 ) ) / 2 );
		return new Transform( ToPosition( t.Translation ), Facing * rotation.Normal );
	}

	/// <summary>From clockwise angles in radians, which turn around Z first, then Y, then X.</summary>
	public static Rotation ToRotation( Vector3 angles ) =>
		Rotation.FromAxis( Vector3.Right, -angles.x.RadianToDegree() )
		* Rotation.FromAxis( Vector3.Forward, -angles.y.RadianToDegree() )
		* Rotation.FromAxis( Vector3.Up, -angles.z.RadianToDegree() );
}
