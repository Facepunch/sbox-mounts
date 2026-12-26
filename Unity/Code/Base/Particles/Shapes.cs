namespace Unity;

/// <summary>Where a particle system's shape module starts its particles, and which way they go, in Unity's local space.</summary>
internal static class Shapes
{
	public static (Vector3 Position, Vector3 Direction) Emit( ParticleSystemData.ShapeModule shape, uint seed )
	{
		float R( int salt ) => UnityParticleSystem.Random01( seed, 100 + salt );
		if ( !shape.Enabled ) return (Vector3.Zero, new Vector3( 0, 0, 1 ));

		Vector3 position, direction;
		float radius = shape.Radius;
		float arc = shape.Arc <= 0 ? 360 : shape.Arc;
		switch ( shape.Type )
		{
			case 0: // sphere
			case 2: // hemisphere
			{
				direction = OnSphere( R( 0 ), R( 1 ) );
				if ( shape.Type == 2 ) direction.z = MathF.Abs( direction.z );
				position = direction * radius * Shell( shape.RadiusThickness, R( 2 ), 3 );
				break;
			}
			case 4: // cone, from its base
			case 8: // cone volume
			{
				float a = R( 0 ) * arc * MathF.PI / 180;
				float f = Shell( shape.RadiusThickness, R( 1 ), 2 );
				var radial = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0 );
				position = radial * radius * f;
				// Particles lean out by the cone's angle at its rim, less towards its middle.
				float tilt = shape.Angle * MathF.PI / 180 * f;
				direction = radial * MathF.Sin( tilt ) + new Vector3( 0, 0, MathF.Cos( tilt ) );
				if ( shape.Type == 8 ) position += direction * shape.Length * R( 2 ) / MathF.Max( direction.z, 0.0001f );
				break;
			}
			case 5: // box
				position = new Vector3( R( 0 ) - 0.5f, R( 1 ) - 0.5f, R( 2 ) - 0.5f );
				direction = new Vector3( 0, 0, 1 );
				break;
			case 15: // box shell: a face
			{
				int axis = (int)(R( 3 ) * 3);
				position = new Vector3( R( 0 ) - 0.5f, R( 1 ) - 0.5f, R( 2 ) - 0.5f );
				position[axis] = R( 4 ) < 0.5f ? -0.5f : 0.5f;
				direction = new Vector3( 0, 0, 1 );
				break;
			}
			case 16: // box edge
			{
				int axis = (int)(R( 3 ) * 3);
				position = new Vector3( R( 0 ) < 0.5f ? -0.5f : 0.5f, R( 1 ) < 0.5f ? -0.5f : 0.5f, R( 2 ) < 0.5f ? -0.5f : 0.5f );
				position[axis] = R( 4 ) - 0.5f;
				direction = new Vector3( 0, 0, 1 );
				break;
			}
			case 10: // circle
			{
				float a = R( 0 ) * arc * MathF.PI / 180;
				var radial = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0 );
				position = radial * radius * Shell( shape.RadiusThickness, R( 1 ), 2 );
				direction = radial;
				break;
			}
			case 12: // edge, along x
				position = new Vector3( (R( 0 ) * 2 - 1) * radius, 0, 0 );
				direction = new Vector3( 0, 1, 0 );
				break;
			case 17: // donut
			{
				float a = R( 0 ) * arc * MathF.PI / 180, b = R( 1 ) * MathF.PI * 2;
				var ring = new Vector3( MathF.Cos( a ), MathF.Sin( a ), 0 );
				var tube = ring * MathF.Cos( b ) + new Vector3( 0, 0, MathF.Sin( b ) );
				position = ring * radius + tube * shape.DonutRadius * Shell( shape.RadiusThickness, R( 2 ), 2 );
				direction = tube;
				break;
			}
			case 18: // rectangle
				position = new Vector3( R( 0 ) - 0.5f, R( 1 ) - 0.5f, 0 );
				direction = new Vector3( 0, 0, 1 );
				break;
			default: // meshes and sprites: a sphere of their rough size
				direction = OnSphere( R( 0 ), R( 1 ) );
				position = direction * radius * 0.5f;
				break;
		}

		if ( shape.SphericalDirection > 0 && position.LengthSquared > 0 )
			direction = Vector3.Lerp( direction, position.Normal, shape.SphericalDirection );
		if ( shape.RandomDirection > 0 )
			direction = Vector3.Lerp( direction, OnSphere( R( 5 ), R( 6 ) ), shape.RandomDirection );
		if ( shape.RandomPosition > 0 )
			position += OnSphere( R( 7 ), R( 8 ) ) * shape.RandomPosition * R( 9 );

		// The shape's own placement: scaled, turned (Unity's Euler order is z, x, then y) and moved
		var turn = EulerZXY( shape.Rotation );
		position = turn * (position * shape.Scale) + shape.Position;
		direction = (turn * (direction * Sign( shape.Scale ))).Normal;
		return (position, direction);
	}

	static Vector3 Sign( Vector3 v ) => new( v.x < 0 ? -1 : 1, v.y < 0 ? -1 : 1, v.z < 0 ? -1 : 1 );

	/// <summary>How far out a point is, 0 to 1: on the rim for no thickness, evenly over area (power 2) or volume (power 3).</summary>
	static float Shell( float thickness, float r, int power )
	{
		float inner = MathF.Pow( 1 - Math.Clamp( thickness, 0, 1 ), power );
		return MathF.Pow( float.Lerp( inner, 1, r ), 1f / power );
	}

	static Vector3 OnSphere( float u, float v )
	{
		float z = u * 2 - 1, a = v * MathF.PI * 2, r = MathF.Sqrt( MathF.Max( 0, 1 - z * z ) );
		return new Vector3( r * MathF.Cos( a ), r * MathF.Sin( a ), z );
	}

	/// <summary>A rotation in Unity's own axes from its Euler angles in degrees, which it applies z, then x, then y.</summary>
	static Rotation EulerZXY( Vector3 degrees )
	{
		static Rotation Axis( Vector3 axis, float d ) => Rotation.FromAxis( axis, d );
		return Axis( new Vector3( 0, 1, 0 ), degrees.y ) * Axis( new Vector3( 1, 0, 0 ), degrees.x ) * Axis( new Vector3( 0, 0, 1 ), degrees.z );
	}
}
