using System;

namespace UnrealEngine4.Formats;

public struct UeVector2
{
	public float X;
	public float Y;
	public UeVector2( float x, float y ) { X = x; Y = y; }
}

public struct UeVector3
{
	public float X;
	public float Y;
	public float Z;
	public UeVector3( float x, float y, float z ) { X = x; Y = y; Z = z; }

	public static UeVector3 operator +( UeVector3 a, UeVector3 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
	public static UeVector3 operator -( UeVector3 a, UeVector3 b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z );
	public static UeVector3 operator *( UeVector3 a, float s ) => new( a.X * s, a.Y * s, a.Z * s );
	public static UeVector3 operator *( float s, UeVector3 a ) => new( a.X * s, a.Y * s, a.Z * s );
	public static UeVector3 operator /( UeVector3 a, float s ) => new( a.X / s, a.Y / s, a.Z / s );

	public float Length => MathF.Sqrt( X * X + Y * Y + Z * Z );
	public UeVector3 Normalize()
	{
		var length = Length;
		return length > 1e-8f ? this / length : new UeVector3( 0, 0, 1 );
	}

	public static UeVector3 Cross( UeVector3 a, UeVector3 b ) =>
		new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );

	public static float Dot( UeVector3 a, UeVector3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}

public struct UeVector4
{
	public float X;
	public float Y;
	public float Z;
	public float W;
	public UeVector4( float x, float y, float z, float w ) { X = x; Y = y; Z = z; W = w; }
}

public struct UeRotator
{
	public float Pitch;
	public float Yaw;
	public float Roll;
	public UeRotator( float pitch, float yaw, float roll ) { Pitch = pitch; Yaw = yaw; Roll = roll; }
}

public struct UeColor
{
	public byte R;
	public byte G;
	public byte B;
	public byte A;
	public UeColor( byte r, byte g, byte b, byte a ) { R = r; G = g; B = b; A = a; }
}

public struct UeMatrix44
{
	// Row-major, row-vector convention: p' = p * M (translation in row 3), matching UE4 FMatrix.
	public float M00, M01, M02, M03;
	public float M10, M11, M12, M13;
	public float M20, M21, M22, M23;
	public float M30, M31, M32, M33;

	public static UeMatrix44 Identity => new()
	{
		M00 = 1, M11 = 1, M22 = 1, M33 = 1
	};

	public static UeMatrix44 FromTranslation( UeVector3 t ) => new()
	{
		M00 = 1, M11 = 1, M22 = 1, M33 = 1,
		M30 = t.X, M31 = t.Y, M32 = t.Z
	};

	public static UeMatrix44 FromScale( UeVector3 s ) => new()
	{
		M00 = s.X, M11 = s.Y, M22 = s.Z, M33 = 1
	};

	public static UeMatrix44 FromRotation( UeRotator r )
	{
		var p = r.Pitch * ( MathF.PI / 180f );
		var y = r.Yaw * ( MathF.PI / 180f );
		var roll = r.Roll * ( MathF.PI / 180f );
		var sp = MathF.Sin( p );
		var cp = MathF.Cos( p );
		var sy = MathF.Sin( y );
		var cy = MathF.Cos( y );
		var sr = MathF.Sin( roll );
		var cr = MathF.Cos( roll );

		return new UeMatrix44
		{
			M00 = cp * cy,
			M01 = cp * sy,
			M02 = sp,
			M10 = sr * sp * cy - cr * sy,
			M11 = sr * sp * sy + cr * cy,
			M12 = -sr * cp,
			M20 = -( cr * sp * cy + sr * sy ),
			M21 = cy * sr - cr * sp * sy,
			M22 = cr * cp,
			M33 = 1
		};
	}

	public static UeMatrix44 FromTransform( UeVector3 location, UeRotator rotation, UeVector3 scale )
	{
		var r = FromRotation( rotation );
		return new UeMatrix44
		{
			M00 = r.M00 * scale.X,
			M01 = r.M01 * scale.X,
			M02 = r.M02 * scale.X,
			M03 = 0,
			M10 = r.M10 * scale.Y,
			M11 = r.M11 * scale.Y,
			M12 = r.M12 * scale.Y,
			M13 = 0,
			M20 = r.M20 * scale.Z,
			M21 = r.M21 * scale.Z,
			M22 = r.M22 * scale.Z,
			M23 = 0,
			M30 = location.X,
			M31 = location.Y,
			M32 = location.Z,
			M33 = 1
		};
	}

	public static UeMatrix44 Multiply( UeMatrix44 a, UeMatrix44 b ) => new()
	{
		M00 = a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20 + a.M03 * b.M30,
		M01 = a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21 + a.M03 * b.M31,
		M02 = a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22 + a.M03 * b.M32,
		M03 = a.M00 * b.M03 + a.M01 * b.M13 + a.M02 * b.M23 + a.M03 * b.M33,
		M10 = a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20 + a.M13 * b.M30,
		M11 = a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31,
		M12 = a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32,
		M13 = a.M10 * b.M03 + a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33,
		M20 = a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20 + a.M23 * b.M30,
		M21 = a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31,
		M22 = a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32,
		M23 = a.M20 * b.M03 + a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33,
		M30 = a.M30 * b.M00 + a.M31 * b.M10 + a.M32 * b.M20 + a.M33 * b.M30,
		M31 = a.M30 * b.M01 + a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31,
		M32 = a.M30 * b.M02 + a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32,
		M33 = a.M30 * b.M03 + a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33
	};

	public UeVector3 TransformPosition( UeVector3 v ) => new(
		v.X * M00 + v.Y * M10 + v.Z * M20 + M30,
		v.X * M01 + v.Y * M11 + v.Z * M21 + M31,
		v.X * M02 + v.Y * M12 + v.Z * M22 + M32 );

	public UeVector3 TransformVector( UeVector3 v ) => new(
		v.X * M00 + v.Y * M10 + v.Z * M20,
		v.X * M01 + v.Y * M11 + v.Z * M21,
		v.X * M02 + v.Y * M12 + v.Z * M22 );
}

public readonly struct UeBoxSphereBounds
{
	public readonly UeVector3 Origin;
	public readonly UeVector3 BoxExtent;
	public readonly float SphereRadius;
	public UeBoxSphereBounds( UeVector3 origin, UeVector3 boxExtent, float sphereRadius )
	{
		Origin = origin;
		BoxExtent = boxExtent;
		SphereRadius = sphereRadius;
	}
}
