using System;

namespace CallOfDuty2.Formats;

/// <summary>A place or direction, without needing the engine.</summary>
public readonly record struct Vec3( float X, float Y, float Z )
{
	public static Vec3 operator +( Vec3 a, Vec3 b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z );
	public static Vec3 operator *( Vec3 a, float b ) => new( a.X * b, a.Y * b, a.Z * b );
	public static float Dot( Vec3 a, Vec3 b ) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
	public static Vec3 Cross( Vec3 a, Vec3 b ) => new( a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X );
}

/// <summary>A rotation, without needing the engine.</summary>
public readonly record struct Quat( float X, float Y, float Z, float W )
{
	public static Quat Identity => new( 0, 0, 0, 1 );

	/// <summary>Files leave out the last number, which is always positive.</summary>
	public static Quat From( short x, short y, short z )
	{
		const float scale = 1 / 32767f;
		float a = x * scale, b = y * scale, c = z * scale;
		return new( a, b, c, MathF.Sqrt( MathF.Max( 0, 1 - a * a - b * b - c * c ) ) );
	}

	/// <summary>One rotation after the other, the right one first.</summary>
	public static Quat operator *( Quat a, Quat b ) => new(
		a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y, a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
		a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W, a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z );

	public Vec3 Rotate( Vec3 v )
	{
		float x = 2 * (Y * v.Z - Z * v.Y), y = 2 * (Z * v.X - X * v.Z), z = 2 * (X * v.Y - Y * v.X);
		return new( v.X + W * x + Y * z - Z * y, v.Y + W * y + Z * x - X * z, v.Z + W * z + X * y - Y * x );
	}
}
