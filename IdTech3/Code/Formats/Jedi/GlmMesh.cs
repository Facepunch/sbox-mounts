namespace IdTech3.jedi;

public sealed class GlmMesh
{
	public sealed record WeightedVertex( Vector3 Position, Vector3 Normal, Vector2 UV, int[] Bones, float[] Weights );
	public sealed record Surface( string Name, string Shader, int Flags, int Parent, WeightedVertex[] Vertices, int[] Indices );
	public string AnimationPath
	{
		get; private init;
	}
	public int BoneCount
	{
		get; private init;
	}
	public Surface[] Surfaces
	{
		get; private init;
	}

	public static GlmMesh Parse( byte[] bytes )
	{
		var r = new GhoulBinary( bytes );
		r.Header( "2LGM", 164 );
		int end = r.Int( 160 );
		r.Range( 0, end );
		int bones = r.Count( 140, 256 ), lods = r.Count( 144, 16 ), count = r.Count( 152, 2048 );
		r.Range( 164, count * 4L, end );
		var hierarchy = new (string Name, string Shader, int Flags, int Parent)[count];
		for ( int i = 0; i < count; i++ )
		{
			int h = checked(164 + r.Int( 164 + i * 4 ));
			r.Range( h, 144, end );
			int children = r.Count( h + 140, count, true );
			r.Range( h + 144, children * 4L, end );
			int parent = r.Int( h + 136 );
			if ( parent < -1 || parent >= count || parent == i )
				throw new InvalidDataException( "Invalid GLM surface parent" );
			hierarchy[i] = (r.Text( h, 64 ).ToLowerInvariant(), r.Text( h + 68, 64 ), r.Int( h + 64 ), parent);
		}

		int lod = r.Int( 148 );
		r.Range( lod, 4 + count * 4L, end );
		int lodEnd = checked(lod + r.Int( lod ));
		r.Range( lod, lodEnd - (long)lod, end );
		var surfaces = new Surface[count];
		for ( int s = 0; s < count; s++ )
		{
			int start = checked(lod + 4 + r.Int( lod + 4 + s * 4 ));
			r.Range( start, 40, lodEnd );
			int index = r.Int( start + 4 ), size = r.Int( start + 36 );
			if ( index < 0 || index >= count || surfaces[index] != null || size < 40 || r.Int( start + 8 ) != -start )
				throw new InvalidDataException( "Invalid GLM surface header" );
			r.Range( start, size, lodEnd );
			int vertices = r.Count( start + 12, 65536, true ), triangles = r.Count( start + 20, 131072, true ), refs = r.Count( start + 28, 32, true );
			int Offset( int field, long length )
			{
				int offset = r.Int( start + field );
				if ( offset < 40 )
					throw new InvalidDataException( "GLM data overlaps surface header" );
				r.Range( offset, length, size );
				return checked(start + offset);
			}

			int vo = Offset( 16, vertices * 40L ), io = Offset( 24, triangles * 12L ), bo = Offset( 32, refs * 4L );
			var boneRefs = new int[refs];
			for ( int i = 0; i < refs; i++ )
			{
				boneRefs[i] = r.Int( bo + i * 4 );
				if ( boneRefs[i] < 0 || boneRefs[i] >= bones )
					throw new InvalidDataException( "Invalid GLM bone reference" );
			}

			var weighted = new WeightedVertex[vertices];
			for ( int i = 0; i < vertices; i++ )
			{
				int v = vo + i * 32;
				uint packed = r.UInt( v + 24 );
				int influences = (int)(packed >> 30) + 1;
				var boneIndices = new int[influences];
				var weights = new float[influences];
				float total = 0;
				for ( int w = 0; w < influences; w++ )
				{
					int local = (int)((packed >> (w * 5)) & 31);
					if ( local >= refs )
						throw new InvalidDataException( "Invalid GLM vertex bone" );
					boneIndices[w] = boneRefs[local];
					weights[w] = w == influences - 1 ? MathF.Max( 0, 1 - total ) : (r.Byte( v + 28 + w ) | (int)((packed >> (12 + 2 * w)) & 768)) / 1023f;
					total += weights[w];
				}

				if ( total < 0.99f || total > 1.01f )
					throw new InvalidDataException( "Invalid GLM weight sum" );
				for ( int w = 0; w < influences; w++ )
					weights[w] /= total;
				int uv = vo + vertices * 32 + i * 8;
				weighted[i] = new WeightedVertex( r.Vector( v + 12 ), r.Vector( v ).Normal, new Vector2( r.Float( uv ), r.Float( uv + 4 ) ), boneIndices, weights );
			}

			var indices = new int[triangles * 3];
			for ( int i = 0; i < indices.Length; i++ )
			{
				indices[i] = r.Int( io + i * 4 );
				if ( indices[i] < 0 || indices[i] >= vertices )
					throw new InvalidDataException( "Invalid GLM triangle" );
			}

			// As with MD3, convert Raven's triangle winding to s&box.
			for ( int i = 0; i < indices.Length; i += 3 )
				(indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
			var h = hierarchy[index];
			surfaces[index] = new Surface( h.Name, h.Shader, h.Flags, h.Parent, weighted, indices );
		}

		string anim = r.Text( 72, 64 ).Replace( '\\', '/' ).ToLowerInvariant();
		if ( anim != "*default" && JediMount.Normalize( anim ) == null )
			throw new InvalidDataException( "Invalid GLA path" );
		return new GlmMesh
		{
			AnimationPath = anim == "*default" ? anim : System.IO.Path.ChangeExtension( anim, ".gla" ),
			BoneCount = bones,
			Surfaces = surfaces
		};
	}
}
