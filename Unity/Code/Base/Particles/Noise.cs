namespace Unity;

/// <summary>The noise module, as gradient noise of Unity's frequency, octaves and strength: Unity's own isn't published.</summary>
internal static class Noise
{
	/// <summary>The velocity it adds, in s&amp;box's axes and inches a second, at a position in Unity metres.</summary>
	public static Vector3 Velocity( ParticleSystemData.NoiseModule noise, Vector3 position, float time, float life, uint seed )
	{
		float r = UnityParticleSystem.Random01( seed, 60 );
		var strength = noise.SeparateAxes
			? new Vector3( noise.Strength.Evaluate( life, r ), noise.StrengthY.Evaluate( life, r ), noise.StrengthZ.Evaluate( life, r ) )
			: new Vector3( noise.Strength.Evaluate( life, r ) );
		strength *= noise.PositionAmount.Evaluate( life, r );
		// Damping keeps the effect the same size whatever the frequency.
		if ( noise.Damping && noise.Frequency > 0 ) strength /= MathF.Max( noise.Frequency, 0.0001f );

		var p = position * noise.Frequency;
		float scroll = noise.ScrollSpeed.Evaluate( life, r ) * time;
		var sum = Vector3.Zero;
		float amplitude = 1, frequency = 1;
		for ( int octave = 0; octave < Math.Clamp( noise.Octaves, 1, 4 ); octave++ )
		{
			var q = p * frequency;
			sum += new Vector3( Gradient( q.x + scroll, q.y, q.z ), Gradient( q.x + 31.4f, q.y + scroll, q.z ), Gradient( q.x, q.y + 17.7f, q.z + scroll ) ) * amplitude;
			amplitude *= noise.OctaveMultiplier;
			frequency *= noise.OctaveScale;
		}
		return Space.Direction( sum * strength ) * Space.Scale;
	}

	/// <summary>Perlin's gradient noise, from -1 to 1.</summary>
	static float Gradient( float x, float y, float z )
	{
		int xi = (int)MathF.Floor( x ), yi = (int)MathF.Floor( y ), zi = (int)MathF.Floor( z );
		float xf = x - xi, yf = y - yi, zf = z - zi;
		float u = Fade( xf ), v = Fade( yf ), w = Fade( zf );
		float Corner( int dx, int dy, int dz )
		{
			uint h = (uint)((xi + dx) * 73856093 ^ (yi + dy) * 19349663 ^ (zi + dz) * 83492791);
			h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
			float gx = (h & 1) == 0 ? 1 : -1, gy = (h & 2) == 0 ? 1 : -1, gz = (h & 4) == 0 ? 1 : -1;
			return gx * (xf - dx) + gy * (yf - dy) + gz * (zf - dz);
		}
		float x00 = float.Lerp( Corner( 0, 0, 0 ), Corner( 1, 0, 0 ), u ), x10 = float.Lerp( Corner( 0, 1, 0 ), Corner( 1, 1, 0 ), u );
		float x01 = float.Lerp( Corner( 0, 0, 1 ), Corner( 1, 0, 1 ), u ), x11 = float.Lerp( Corner( 0, 1, 1 ), Corner( 1, 1, 1 ), u );
		return float.Lerp( float.Lerp( x00, x10, v ), float.Lerp( x01, x11, v ), w ) * 0.6f;
	}

	static float Fade( float t ) => t * t * t * (t * (t * 6 - 15) + 10);
}
