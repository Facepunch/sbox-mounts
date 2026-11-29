namespace CreationEngine.Formats;

/// <summary>
/// The Havok shapes of a NIF, in the model's NIF space.
/// </summary>
public sealed class NifCollision( NifFile file )
{
	/// <summary>Skyrim units in a Havok unit.</summary>
	const float HavokScale = 69.99125f;

	const int MaxDepth = 32;

	public record struct Sphere( Vector3 Center, float Radius, uint Material );
	public record struct Capsule( Vector3 A, Vector3 B, float Radius, uint Material );
	public record struct Hull( Vector3[] Points, uint Material );
	public record struct TriangleMesh( List<Vector3> Vertices, List<int> Indices, uint Material );

	public List<Sphere> Spheres { get; } = [];
	public List<Capsule> Capsules { get; } = [];
	public List<Hull> Hulls { get; } = [];
	public List<TriangleMesh> Meshes { get; } = [];

	/// <summary>Combined mass in kilograms, or zero if nothing was made to move.</summary>
	public float Mass { get; private set; }

	public void Add( int index, NifTransform node )
	{
		if ( file.TypeOf( index ) == "bhkCollisionObject" )
			AddBody( index, node );
	}

	/// <summary>Add what a skeleton's bone is in a ragdoll.</summary>
	public void AddBone( int index, NifTransform node )
	{
		if ( file.TypeOf( index ) == "bhkBlendCollisionObject" )
			AddBody( index, node );
	}

	void AddBody( int index, NifTransform node )
	{
		var reader = file.Open( index );
		reader.Int32(); // target
		reader.UInt16(); // flags
		int body = reader.Int32();

		var type = file.TypeOf( body );
		if ( type is not ("bhkRigidBody" or "bhkRigidBodyT") )
			return;

		reader = file.Open( body );
		int shape = reader.Int32();
		reader.Skip( 48 ); // filter, world object and entity info, and the start of the body info
		var translation = reader.Vector4();
		float x = reader.Single(), y = reader.Single(), z = reader.Single(), w = reader.Single();
		reader.Skip( 96 ); // velocities, inertia and center of mass
		Mass += reader.Single();

		// Only the T variant is offset from its node.
		var transform = type == "bhkRigidBodyT" ? NifTransform.FromQuaternion( x, y, z, w, translation ) : NifTransform.Identity;
		AddShape( shape, node, transform, 0 );
	}

	/// <param name="index">The shape's block.</param>
	/// <param name="node">Where the body is in the model, in NIF units.</param>
	/// <param name="transform">Where the shape is in the body, in Havok units.</param>
	/// <param name="depth">How many shapes contain this one.</param>
	void AddShape( int index, NifTransform node, NifTransform transform, int depth )
	{
		var type = file.TypeOf( index );
		if ( type is null || depth > MaxDepth )
			return;

		Vector3 ToModel( Vector3 point ) => node.Apply( transform.Apply( point ) * HavokScale );
		float scale = transform.Scale * HavokScale * node.Scale;

		var reader = file.Open( index );
		switch ( type )
		{
			case "bhkMoppBvTreeShape":
				AddShape( reader.Int32(), node, transform, depth + 1 );
				break;

			case "bhkListShape" or "bhkConvexListShape":
				foreach ( var child in reader.Refs() )
					AddShape( child, node, transform, depth + 1 );
				break;

			case "bhkTransformShape" or "bhkConvexTransformShape":
				{
					int child = reader.Int32();
					reader.Skip( 16 ); // material, radius and padding
					var x = reader.Vector4();
					var y = reader.Vector4();
					var z = reader.Vector4();
					AddShape( child, node, transform.Combine( FromAxes( x, y, z, reader.Vector4() ) ), depth + 1 );
					break;
				}

			case "bhkSphereShape":
				{
					uint material = reader.UInt32();
					Spheres.Add( new( ToModel( default ), reader.Single() * scale, material ) );
					break;
				}

			case "bhkCapsuleShape":
				{
					uint material = reader.UInt32();
					reader.Skip( 12 ); // radius and padding
					var a = reader.Vector3();
					float radius = reader.Single();
					var b = reader.Vector3();
					Capsules.Add( new( ToModel( a ), ToModel( b ), MathF.Max( radius, reader.Single() ) * scale, material ) );
					break;
				}

			case "bhkCylinderShape":
				{
					uint material = reader.UInt32();
					reader.Skip( 12 ); // radius and padding
					var a = reader.Vector4();
					var b = reader.Vector4();
					AddCylinder( a, b, reader.Single(), material, ToModel );
					break;
				}

			case "bhkBoxShape":
				{
					uint material = reader.UInt32();
					reader.Skip( 12 ); // radius and padding
					var extents = reader.Vector3();
					var points = new Vector3[8];
					for ( int i = 0; i < points.Length; i++ )
						points[i] = ToModel( new( (i & 1) != 0 ? extents.x : -extents.x, (i & 2) != 0 ? extents.y : -extents.y, (i & 4) != 0 ? extents.z : -extents.z ) );
					Hulls.Add( new( points, material ) );
					break;
				}

			case "bhkConvexVerticesShape":
				{
					uint material = reader.UInt32();
					reader.Skip( 28 ); // radius and properties
					var points = new Vector3[reader.Count( 16 )];
					for ( int i = 0; i < points.Length; i++ )
						points[i] = ToModel( reader.Vector4() );
					Hulls.Add( new( points, material ) );
					break;
				}

			case "bhkCompressedMeshShape":
				reader.Skip( 52 ); // target, radius and scale
				AddCompressedMesh( reader.Int32(), ToModel );
				break;

			case "bhkNiTriStripsShape":
				{
					uint material = reader.UInt32();
					reader.Skip( 28 ); // radius, padding and growth
					reader.Skip( 16 ); // scale
					foreach ( var child in reader.Refs() )
					{
						// Unlike everything else these are in NIF units.
						if ( NifScene.ReadGeometryData( file, child ) is { } strips )
							Meshes.Add( new( strips.Positions.Select( p => ToModel( p / HavokScale ) ).ToList(), strips.Indices.ToList(), material ) );
					}
					break;
				}
		}
	}

	static NifTransform FromAxes( Vector3 x, Vector3 y, Vector3 z, Vector3 translation )
	{
		float scale = x.Length;
		return scale > 0 ? new( x / scale, y / scale, z / scale, translation, scale ) : new( x, y, z, translation, 0 );
	}

	void AddCylinder( Vector3 a, Vector3 b, float radius, uint material, Func<Vector3, Vector3> toModel )
	{
		const int segments = 12;
		var axis = (b - a).Normal;
		var side = Vector3.Cross( axis, MathF.Abs( axis.z ) < 0.9f ? new Vector3( 0, 0, 1 ) : new Vector3( 1, 0, 0 ) ).Normal;
		var up = Vector3.Cross( axis, side );

		var points = new Vector3[segments * 2];
		for ( int i = 0; i < segments; i++ )
		{
			float angle = MathF.Tau * i / segments;
			var offset = (side * MathF.Cos( angle ) + up * MathF.Sin( angle )) * radius;
			points[i * 2] = toModel( a + offset );
			points[i * 2 + 1] = toModel( b + offset );
		}
		Hulls.Add( new( points, material ) );
	}

	/// <summary>
	/// bhkCompressedMeshShapeData: a list of large triangles, and chunks of quantized ones.
	/// </summary>
	void AddCompressedMesh( int index, Func<Vector3, Vector3> toModel )
	{
		const float precision = 1 / 1000f;

		if ( file.TypeOf( index ) != "bhkCompressedMeshShapeData" )
			return;

		var reader = file.Open( index );
		reader.Skip( 54 ); // index encoding, error, bounds, and welding and material types
		reader.Skip( reader.Count( 4 ) * 4 );
		reader.Skip( reader.Count( 2 ) * 2 );
		reader.Skip( reader.Count( 1 ) );

		var materials = new uint[reader.Count( 8 )];
		for ( int i = 0; i < materials.Length; i++ )
		{
			materials[i] = reader.UInt32();
			reader.UInt32(); // filter
		}
		reader.UInt32(); // named materials

		var transforms = new NifTransform[reader.Count( 32 )];
		for ( int i = 0; i < transforms.Length; i++ )
		{
			var translation = reader.Vector4();
			transforms[i] = NifTransform.FromQuaternion( reader.Single(), reader.Single(), reader.Single(), reader.Single(), translation );
		}

		uint MaterialAt( uint i ) => i < materials.Length ? materials[i] : 0;
		var meshes = new Dictionary<uint, TriangleMesh>();
		TriangleMesh MeshFor( uint material )
		{
			if ( !meshes.TryGetValue( material, out var mesh ) )
				meshes[material] = mesh = new( [], [], material );
			return mesh;
		}

		var vertices = new Vector3[reader.Count( 16 )];
		for ( int i = 0; i < vertices.Length; i++ )
			vertices[i] = toModel( reader.Vector4() );

		int triangles = reader.Count( 12 );
		for ( int i = 0; i < triangles; i++ )
		{
			int a = reader.UInt16(), b = reader.UInt16(), c = reader.UInt16();
			AddTriangle( MeshFor( MaterialAt( reader.UInt32() ) ), vertices, a, b, c );
			reader.UInt16(); // welding
		}

		int chunks = reader.Count( 1 );
		for ( int i = 0; i < chunks; i++ )
		{
			var origin = reader.Vector4();
			var mesh = MeshFor( MaterialAt( reader.UInt32() ) );
			reader.UInt16(); // reference
			int transformIndex = reader.UInt16();
			var transform = transformIndex < transforms.Length ? transforms[transformIndex] : NifTransform.Identity;

			var points = new Vector3[reader.Count( 2 ) / 3];
			for ( int v = 0; v < points.Length; v++ )
				points[v] = toModel( transform.Apply( origin + new Vector3( reader.UInt16(), reader.UInt16(), reader.UInt16() ) * precision ) );

			var indices = UInt16s( ref reader );
			var strips = UInt16s( ref reader );
			UInt16s( ref reader ); // welding

			int offset = 0;
			foreach ( var length in strips )
			{
				for ( int t = 2; t < length && offset + t < indices.Length; t++ )
					AddTriangle( mesh, points, indices[offset + t - 2], indices[offset + t - 1 + (t & 1)], indices[offset + t - (t & 1)] );
				offset += length;
			}
			for ( ; offset + 2 < indices.Length; offset += 3 )
				AddTriangle( mesh, points, indices[offset], indices[offset + 1], indices[offset + 2] );
		}

		Meshes.AddRange( meshes.Values.Where( x => x.Indices.Count > 0 ) );
	}

	static int[] UInt16s( ref NifReader reader )
	{
		var values = new int[reader.Count( 2 )];
		for ( int i = 0; i < values.Length; i++ )
			values[i] = reader.UInt16();
		return values;
	}

	static void AddTriangle( TriangleMesh mesh, Vector3[] points, int a, int b, int c )
	{
		if ( a >= points.Length || b >= points.Length || c >= points.Length )
			throw new InvalidDataException( "NIF collision triangle is outside its vertices." );

		int first = mesh.Vertices.Count;
		mesh.Vertices.Add( points[a] );
		mesh.Vertices.Add( points[b] );
		mesh.Vertices.Add( points[c] );
		for ( int i = 0; i < 3; i++ )
			mesh.Indices.Add( first + i );
	}
}
