using System.Buffers.Binary;

namespace Unity;

/// <summary>A level's baked light probes: points with second order harmonics, and the tetrahedra Unity blends through.</summary>
internal sealed class LightProbeData
{
	public Vector3[] Positions { get; }

	/// <summary>27 per probe, nine per channel. Unity keeps them premultiplied, so they evaluate to the diffuse light itself.</summary>
	public float[] Coefficients { get; }

	readonly int[] tetrahedra;

	public LightProbeData( ObjectRef self )
	{
		var reader = self.Open();
		reader.String();
		int count = reader.Int32();
		var tets = new List<int>( count * 4 );
		for ( int i = 0; i < count; i++ )
		{
			int a = reader.Int32(), b = reader.Int32(), c = reader.Int32(), d = reader.Int32();
			reader.Skip( 16 + 48 ); // neighbours, and a matrix to barycentric coordinates
			// The outer cells, which extrapolate past the probes along the hull's rays, have no fourth probe.
			if ( d >= 0 ) tets.AddRange( [a, b, c, d] );
		}
		tetrahedra = [.. tets];
		reader.SkipArray( 12 ); // hull rays
		reader.SkipArray( 24 ); // probe sets
		Positions = reader.Array( reader.Vector3 );
		reader.SkipArray( 20 ); // probes outside the tetrahedra
		int probes = reader.Count( 108 );
		Coefficients = new float[probes * 27];
		for ( int i = 0; i < Coefficients.Length; i++ ) Coefficients[i] = reader.Single();
	}

	/// <summary>
	/// The diffuse light along each axis at cell centres over <paramref name="bounds"/>: six RGBA half slabs along z, for
	/// +X, +Y, +Z, -X, -Y and -Z, as a light probe volume reads them. Cells outside every tetrahedron take the nearest's.
	/// </summary>
	public byte[] AmbientCube( BBox bounds, int width, int height, int depth, Vector3 offset, float scale )
	{
		int cells = width * height * depth;
		var sh = new float[cells * 27];
		var filled = new bool[cells];
		var size = bounds.Size;
		var cell = new Vector3( size.x / width, size.y / height, size.z / depth );

		// Each cell centre in the tetrahedron it falls in
		for ( int t = 0; t < tetrahedra.Length; t += 4 )
		{
			var a = Local( Positions[tetrahedra[t]] ); var b = Local( Positions[tetrahedra[t + 1]] );
			var c = Local( Positions[tetrahedra[t + 2]] ); var d = Local( Positions[tetrahedra[t + 3]] );
			var min = Vector3.Min( Vector3.Min( a, b ), Vector3.Min( c, d ) );
			var max = Vector3.Max( Vector3.Max( a, b ), Vector3.Max( c, d ) );
			int x0 = Math.Max( 0, (int)MathF.Ceiling( min.x - 0.5f ) ), x1 = Math.Min( width - 1, (int)MathF.Floor( max.x - 0.5f ) );
			int y0 = Math.Max( 0, (int)MathF.Ceiling( min.y - 0.5f ) ), y1 = Math.Min( height - 1, (int)MathF.Floor( max.y - 0.5f ) );
			int z0 = Math.Max( 0, (int)MathF.Ceiling( min.z - 0.5f ) ), z1 = Math.Min( depth - 1, (int)MathF.Floor( max.z - 0.5f ) );
			if ( x0 > x1 || y0 > y1 || z0 > z1 ) continue;

			var e1 = b - a; var e2 = c - a; var e3 = d - a;
			float det = Vector3.Dot( e1, Vector3.Cross( e2, e3 ) );
			if ( MathF.Abs( det ) < 1e-6f ) continue;
			for ( int z = z0; z <= z1; z++ )
				for ( int y = y0; y <= y1; y++ )
					for ( int x = x0; x <= x1; x++ )
					{
						int i = (z * height + y) * width + x;
						if ( filled[i] ) continue;
						var p = new Vector3( x + 0.5f, y + 0.5f, z + 0.5f ) - a;
						float u = Vector3.Dot( p, Vector3.Cross( e2, e3 ) ) / det;
						float v = Vector3.Dot( e1, Vector3.Cross( p, e3 ) ) / det;
						float w = Vector3.Dot( e1, Vector3.Cross( e2, p ) ) / det;
						const float Edge = -1e-4f;
						if ( u < Edge || v < Edge || w < Edge || u + v + w > 1 - Edge ) continue;
						filled[i] = true;
						Blend( sh, i, tetrahedra[t], 1 - u - v - w );
						Blend( sh, i, tetrahedra[t + 1], u );
						Blend( sh, i, tetrahedra[t + 2], v );
						Blend( sh, i, tetrahedra[t + 3], w );
					}
		}

		Spread( sh, filled, width, height, depth );

		// Our axes in Unity's: +X is its +z, +Y its -x, +Z its +y.
		Vector3[] faces = [new( 0, 0, 1 ), new( -1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, -1 ), new( 1, 0, 0 ), new( 0, -1, 0 )];
		var bytes = new byte[cells * 6 * 8];
		for ( int f = 0; f < 6; f++ )
			for ( int i = 0; i < cells; i++ )
			{
				var texel = bytes.AsSpan( (f * cells + i) * 8, 8 );
				for ( int channel = 0; channel < 3; channel++ )
					BinaryPrimitives.WriteHalfLittleEndian( texel[(channel * 2)..],
						(Half)MathF.Max( 0, Evaluate( sh.AsSpan( i * 27 + channel * 9, 9 ), faces[f] ) * scale ) );
				BinaryPrimitives.WriteHalfLittleEndian( texel[6..], (Half)1 );
			}
		return bytes;

		// A probe's position in cells from the grid's corner
		Vector3 Local( Vector3 unity ) => (Space.Position( unity - offset ) - bounds.Mins) / cell;
	}

	void Blend( float[] sh, int cell, int probe, float weight )
	{
		for ( int k = 0; k < 27; k++ ) sh[cell * 27 + k] += Coefficients[probe * 27 + k] * weight;
	}

	/// <summary>Fills each empty cell from its nearest filled one, a step at a time outwards.</summary>
	static void Spread( float[] sh, bool[] filled, int width, int height, int depth )
	{
		var queue = new Queue<int>();
		for ( int i = 0; i < filled.Length; i++ ) if ( filled[i] ) queue.Enqueue( i );
		while ( queue.TryDequeue( out int i ) )
		{
			int x = i % width, y = i / width % height, z = i / (width * height);
			if ( x > 0 ) Visit( i - 1 );
			if ( x < width - 1 ) Visit( i + 1 );
			if ( y > 0 ) Visit( i - width );
			if ( y < height - 1 ) Visit( i + width );
			if ( z > 0 ) Visit( i - width * height );
			if ( z < depth - 1 ) Visit( i + width * height );

			void Visit( int j )
			{
				if ( filled[j] ) return;
				filled[j] = true;
				Array.Copy( sh, i * 27, sh, j * 27, 27 );
				queue.Enqueue( j );
			}
		}
	}

	/// <summary>One channel's light from a direction in Unity's space, as its shaders evaluate premultiplied coefficients.</summary>
	static float Evaluate( ReadOnlySpan<float> c, Vector3 n ) =>
		c[0] + c[1] * n.y + c[2] * n.z + c[3] * n.x + c[4] * n.x * n.y + c[5] * n.y * n.z + c[6] * (3 * n.z * n.z - 1)
		+ c[7] * n.x * n.z + c[8] * (n.x * n.x - n.y * n.y);
}
