using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal static class Ue4Convert
{
	public const float InchesPerCentimeter = 0.3937007874f;

	public static Vector3 Point( UeVector3 v ) => new( v.X * InchesPerCentimeter, -v.Y * InchesPerCentimeter, v.Z * InchesPerCentimeter );

	public static Vector3 Vector( UeVector3 v ) => new Vector3( v.X, -v.Y, v.Z ).Normal;

	public static Vector2 Uv( UeVector2 v ) => new( v.X, v.Y );

	public static Transform ToDecalTransform( UeMatrix44 m )
	{
		var x = new Vector3( m.M00, -m.M01, m.M02 );
		var y = new Vector3( -m.M10, m.M11, -m.M12 );
		var z = new Vector3( m.M20, -m.M21, m.M22 );
		var scale = new Vector3( x.Length, y.Length, z.Length );
		var position = Point( new UeVector3( m.M30, m.M31, m.M32 ) );
		if ( scale.x <= 1e-6f || scale.y <= 1e-6f || scale.z <= 1e-6f )
			return new Transform( position, Rotation.Identity, scale );
		var rotation = Rotation.LookAt( x / scale.x, z / scale.z );
		return new Transform( position, rotation, scale );
	}

	public static Transform ToTransform( UeMatrix44 m )
	{
		var x = new Vector3( m.M00, -m.M01, m.M02 );
		var y = new Vector3( -m.M10, m.M11, -m.M12 );
		var z = new Vector3( m.M20, -m.M21, m.M22 );
		var scale = new Vector3( x.Length, y.Length, z.Length );
		var position = Point( new UeVector3( m.M30, m.M31, m.M32 ) );
		if ( scale.x <= 1e-6f || scale.y <= 1e-6f || scale.z <= 1e-6f )
			return new Transform( position, Rotation.Identity, scale );

		if ( Vector3.Dot( Vector3.Cross( x, y ), z ) < 0 )
			scale = scale.WithX( -scale.x );
		var rotation = Rotation.LookAt( x / scale.x, z / scale.z );
		return new Transform( position, rotation, scale );
	}

	public static Color ToColor( UeColor color ) => new( color.R / 255f, color.G / 255f, color.B / 255f, 1f );
}
