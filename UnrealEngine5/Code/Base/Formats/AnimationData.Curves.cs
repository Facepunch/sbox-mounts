namespace UnrealEngine5;

internal sealed partial class AnimationData
{
	enum CurveFormat : byte { Empty, Constant, Linear, Cubic, Mixed, Weighted }

	// Compressed rich curves store a descriptor per name, then separate runs of
	// interpolation modes, key times and values. Sample at the bone frame times.
	public IEnumerable<(string Name, float[] Values)> ReadCurves( int frames, float from, float to )
	{
		for ( int i = 0; i < curves.Length; i++ )
		{
			var descriptor = curveData.At( i * 12 );
			var format = (CurveFormat)descriptor.Byte();
			if ( descriptor.Byte() != 1 || descriptor.Byte() != 4 || descriptor.Byte() != 4 )
				throw new NotSupportedException( "Expected float curve times and constant extrapolation." );
			var values = new float[frames];
			if ( format == CurveFormat.Constant )
				Array.Fill( values, descriptor.Float() );
			else
				SampleCurve( format, descriptor.Int32(), descriptor.Int32(), values, from, to );
			yield return (curves[i], values);
		}
	}

	void SampleCurve( CurveFormat format, int count, int offset, float[] values, float from, float to )
	{
		var r = curveData.At( offset );
		int modeBytes = format switch { CurveFormat.Mixed => count, CurveFormat.Weighted => count * 2, _ => 0 };
		var modes = r.Take( modeBytes );
		r.Take( -modeBytes & 3 );
		int stride = format switch { CurveFormat.Linear => 1, CurveFormat.Weighted => 5, _ => 3 };
		if ( count <= 0 || count > r.Remaining / (4 * (stride + 1)) ) throw new InvalidDataException( "Invalid curve." );
		var times = new float[count];
		var keys = new float[count * stride];
		for ( int i = 0; i < times.Length; i++ ) times[i] = r.Float();
		for ( int i = 0; i < keys.Length; i++ ) keys[i] = r.Float();

		int k = 0;
		for ( int i = 0; i < values.Length; i++ )
		{
			float time = from + (to - from) * i / (values.Length - 1);
			while ( k + 1 < count && time >= times[k + 1] ) k++;
			while ( k > 0 && time < times[k] ) k--;
			int a = k * stride, b = a + stride;
			var mode = modes.IsEmpty ? format : (CurveFormat)modes[k];
			if ( time <= times[k] || k + 1 == count || mode == CurveFormat.Constant )
			{
				values[i] = keys[a];
				continue;
			}
			float dt = times[k + 1] - times[k];
			float t = (time - times[k]) / dt;
			if ( mode == CurveFormat.Linear )
			{
				values[i] = keys[a] + (keys[b] - keys[a]) * t;
				continue;
			}

			float leave = keys[a + 2], arrive = keys[b + 1];
			float x1 = dt / 3, x2 = dt / 3;
			if ( format == CurveFormat.Weighted )
			{
				if ( (modes[count + k] & 2) != 0 ) x1 = keys[a + 4] / MathF.Sqrt( 1 + leave * leave );
				if ( (modes[count + k + 1] & 1) != 0 ) x2 = keys[b + 3] / MathF.Sqrt( 1 + arrive * arrive );
				// A weighted tangent changes the time coordinate of the cubic too.
				float low = 0, high = 1;
				for ( int step = 0; step < 20; step++ )
				{
					float mid = (low + high) * 0.5f;
					if ( Bezier( 0, x1, dt - x2, dt, mid ) < time - times[k] ) low = mid; else high = mid;
				}
				t = (low + high) * 0.5f;
			}
			values[i] = Bezier( keys[a], keys[a] + leave * x1, keys[b] - arrive * x2, keys[b], t );
		}
	}

	static float Bezier( float a, float b, float c, float d, float t )
	{
		float s = 1 - t;
		return s * s * (s * a + 3 * t * b) + t * t * (3 * s * c + t * d);
	}
}
