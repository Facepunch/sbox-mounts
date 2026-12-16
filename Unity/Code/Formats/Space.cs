using System.Numerics;

namespace Unity;

/// <summary>Converts from Unity's left-handed metres with Y up to right-handed inches with X forward and Z up.</summary>
internal static class Space
{
	public const float Scale = 39.37f;

	public static Vector3 Position( Vector3 v ) => Direction( v ) * Scale;
	public static Vector3 Direction( Vector3 v ) => new( v.z, -v.x, v.y );
	public static Vector3 Size( Vector3 v ) => new( v.z, v.x, v.y );
	public static Rotation Rotate( Rotation q ) => new( -q.z, q.x, -q.y, q.w );

	/// <summary>Meshes that are only mirrored by the change of space keep their winding.</summary>
	public static Matrix4x4 Matrix( Vector3 position, Rotation rotation, Vector3 scale )
	{
		var r = Rotate( rotation );
		var s = Size( scale );
		var p = Position( position );
		var matrix = Matrix4x4.CreateScale( s.x, s.y, s.z ) * Matrix4x4.CreateFromQuaternion( new( r.x, r.y, r.z, r.w ) );
		matrix.Translation = new( p.x, p.y, p.z );
		return matrix;
	}

	/// <summary>A bone's bind matrix, which stores a column vector matrix in row order.</summary>
	public static Matrix4x4 Matrix( Matrix4 m )
	{
		// Row i and column j of the original end up at these places, with these signs.
		static (int Index, float Sign) Axis( int i ) => i switch { 0 => (2, 1), 1 => (0, -1), _ => (1, 1) };
		Span<float> source = [m.M00, m.M01, m.M02, m.M03, m.M10, m.M11, m.M12, m.M13, m.M20, m.M21, m.M22, m.M23];
		var result = Matrix4x4.Identity;
		for ( int row = 0; row < 3; row++ )
		{
			var (from, sign) = Axis( row );
			for ( int column = 0; column < 3; column++ )
			{
				var (fromColumn, columnSign) = Axis( column );
				result[column, row] = source[from * 4 + fromColumn] * sign * columnSign;
			}
			result[3, row] = source[from * 4 + 3] * sign * Scale;
		}
		return result;
	}

	public static Vector3 Transform( this Matrix4x4 matrix, Vector3 v )
	{
		var result = System.Numerics.Vector3.Transform( new( v.x, v.y, v.z ), matrix );
		return new( result.X, result.Y, result.Z );
	}

	/// <summary>Splits a matrix into position, rotation and scale. Returns false if it's skewed, so no scale can match it.</summary>
	public static bool TryDecompose( this Matrix4x4 matrix, out Transform transform )
	{
		var x = new Vector3( matrix.M11, matrix.M12, matrix.M13 );
		var y = new Vector3( matrix.M21, matrix.M22, matrix.M23 );
		var z = new Vector3( matrix.M31, matrix.M32, matrix.M33 );
		var scale = new Vector3( x.Length, y.Length, z.Length );
		var position = new Vector3( matrix.M41, matrix.M42, matrix.M43 );

		// Flattened objects have no direction left on the flat axis.
		if ( scale.x < 1e-6f || scale.y < 1e-6f || scale.z < 1e-6f )
		{
			transform = new( position, Rotation.Identity, 0 );
			return false;
		}

		x /= scale.x;
		y /= scale.y;
		z /= scale.z;
		if ( Vector3.Dot( Vector3.Cross( x, y ), z ) < 0 )
		{
			scale.x = -scale.x;
			x = -x;
		}

		var rotation = Quaternion.Normalize( Quaternion.CreateFromRotationMatrix( new(
			x.x, x.y, x.z, 0,
			y.x, y.y, y.z, 0,
			z.x, z.y, z.z, 0,
			0, 0, 0, 1 ) ) );
		transform = new( position, new( rotation.X, rotation.Y, rotation.Z, rotation.W ), scale );
		const float tolerance = 0.01f;
		return MathF.Abs( Vector3.Dot( x, y ) ) < tolerance && MathF.Abs( Vector3.Dot( y, z ) ) < tolerance && MathF.Abs( Vector3.Dot( x, z ) ) < tolerance;
	}
}
