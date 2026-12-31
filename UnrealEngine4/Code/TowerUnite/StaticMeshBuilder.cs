using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

internal static class StaticMeshBuilder
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	public static Model Build( TowerUniteMount host, string packagePath, string?[] overrides, string modelPath, UeMeshGeometry? parsed = null )
	{
		var package = host.ReadPackage( packagePath ) ?? throw new InvalidDataException( $"Missing mesh package {packagePath}" );
		var geometry = parsed ?? UeStaticMesh.Parse( package );
		var collision = UeCollision.Parse( package );
		return BuildGeometry( host, geometry, collision, overrides, modelPath, null, null );
	}

	public static Model BuildWorldGeometry( TowerUniteMount host, UeMeshGeometry geometry, string?[] overrides, string modelPath,
		Func<UeVector3, Vector3> positionTransform, Func<UeVector3, Vector3>? normalTransform = null )
	{
		return BuildGeometry( host, geometry, null, overrides, modelPath, positionTransform, normalTransform );
	}

	public static Model BuildGenerated( TowerUniteMount host, UeMeshGeometry geometry, Material material, string modelPath )
	{
		if ( geometry.Positions.Length == 0 || geometry.Indices.Length < 3 ) throw new InvalidDataException( $"Generated mesh {modelPath} has no geometry" );
		var vertices = new Vertex[geometry.Positions.Length];
		for ( var i = 0; i < vertices.Length; i++ )
		{
			vertices[i] = new Vertex
			{
				Position = Ue4Convert.Point( geometry.Positions[i] ),
				Normal = Ue4Convert.Vector( geometry.Normals.Length > i ? geometry.Normals[i] : new UeVector3( 0, 0, 1 ) ),
				Uv = geometry.Uvs.Length > i ? Ue4Convert.Uv( geometry.Uvs[i] ) : default,
				Bones = default,
				Weights = new Color32( 255, 0, 0, 0 )
			};
		}
		ComputeTangents( vertices, geometry.Indices );
		var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var vertex in vertices )
		{
			min = new Vector3( MathF.Min( min.x, vertex.Position.x ), MathF.Min( min.y, vertex.Position.y ), MathF.Min( min.z, vertex.Position.z ) );
			max = new Vector3( MathF.Max( max.x, vertex.Position.x ), MathF.Max( max.y, vertex.Position.y ), MathF.Max( max.z, vertex.Position.z ) );
		}
		var bounds = new BBox { Mins = min, Maxs = max };
		var indices = new int[geometry.Indices.Length];
		for ( var i = 0; i < indices.Length; i++ ) indices[i] = (int)geometry.Indices[i];
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		mesh.Bounds = bounds;
		var builder = Model.Builder.WithName( modelPath );
		builder.AddMesh( mesh );
		builder.AddTraceMesh( vertices.Select( v => v.Position ).ToArray(), indices );
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, bounds );
		builder.WithViewBounds( bounds );
		builder.WithHullBounds( bounds );
		return builder.Create();
	}

	static Model BuildGeometry( TowerUniteMount host, UeMeshGeometry geometry, UeCollisionShapeData? collision, string?[] overrides, string modelPath,
		Func<UeVector3, Vector3>? positionTransform, Func<UeVector3, Vector3>? normalTransform )
	{
		if ( geometry.Sections.Count == 0 || geometry.Indices.Length == 0 || geometry.Positions.Length == 0 )
			throw new InvalidDataException( $"Mesh {modelPath} has no usable geometry" );

		var vertices = new Vertex[geometry.Positions.Length];
		for ( var i = 0; i < vertices.Length; i++ )
		{
			var normal = geometry.Normals.Length > i ? geometry.Normals[i] : new UeVector3( 0, 0, 1 );
			vertices[i] = new Vertex
			{
				Position = positionTransform != null ? positionTransform( geometry.Positions[i] ) : Ue4Convert.Point( geometry.Positions[i] ),
				Normal = normalTransform != null ? normalTransform( normal ) : Ue4Convert.Vector( normal ),
				Uv = geometry.Uvs.Length > i ? Ue4Convert.Uv( geometry.Uvs[i] ) : default,
				Bones = default,
				Weights = new Color32( 255, 0, 0, 0 )
			};
		}
		ComputeTangents( vertices, geometry.Indices );

		var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var vertex in vertices )
		{
			min = new Vector3( MathF.Min( min.x, vertex.Position.x ), MathF.Min( min.y, vertex.Position.y ), MathF.Min( min.z, vertex.Position.z ) );
			max = new Vector3( MathF.Max( max.x, vertex.Position.x ), MathF.Max( max.y, vertex.Position.y ), MathF.Max( max.z, vertex.Position.z ) );
		}
		var bounds = new BBox { Mins = min, Maxs = max };

		var builder = Model.Builder.WithName( modelPath );
		var traceIndices = new List<int>( geometry.Indices.Length );
		var meshCount = 0;

		foreach ( var section in geometry.Sections )
		{
			if ( section.NumTriangles <= 0 ) continue;
			var sectionIndices = new int[section.NumTriangles * 3];
			var write = 0;
			for ( var t = 0; t < section.NumTriangles; t++ )
			{
				var first = section.FirstIndex + t * 3;
				if ( first + 2 >= geometry.Indices.Length ) break;
				var a = (int)geometry.Indices[first];
				var b = (int)geometry.Indices[first + 1];
				var c = (int)geometry.Indices[first + 2];
				sectionIndices[write++] = a;
				sectionIndices[write++] = b;
				sectionIndices[write++] = c;
				traceIndices.Add( a );
				traceIndices.Add( b );
				traceIndices.Add( c );
			}
			if ( write == 0 ) continue;

			var material = ResolveMaterial( host, geometry, overrides, section.MaterialIndex );
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
			var indices = write == sectionIndices.Length ? sectionIndices : sectionIndices[..write];
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
			meshCount++;
		}

		if ( meshCount == 0 ) throw new InvalidDataException( $"Mesh {modelPath} has no non-empty sections" );

		if ( collision != null )
		{
			var tracePositions = new Vector3[vertices.Length];
			for ( var i = 0; i < vertices.Length; i++ ) tracePositions[i] = vertices[i].Position;
			var traceArray = traceIndices.ToArray();
			builder.AddTraceMesh( tracePositions, traceArray );
			if ( !AddCollisionShapes( builder, collision ) )
				builder.AddCollisionMesh( tracePositions, traceArray );
		}
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, bounds );
		builder.WithViewBounds( bounds );
		builder.WithHullBounds( bounds );
		return builder.Create();
	}

	static bool AddCollisionShapes( ModelBuilder builder, UeCollisionShapeData collision )
	{
		var added = false;
		const float k = Ue4Convert.InchesPerCentimeter;

		foreach ( var sphere in collision.Spheres )
		{
			builder.AddCollisionSphere( sphere.Radius * k, Ue4Convert.Point( sphere.Center ) );
			added = true;
		}

		foreach ( var box in collision.Boxes )
		{
			var m = UeMatrix44.FromRotation( box.Rotation );
			var axisX = new Vector3( m.M00, -m.M01, m.M02 ).Normal;
			var axisZ = new Vector3( m.M20, -m.M21, m.M22 ).Normal;
			var rotation = Rotation.LookAt( axisX, axisZ );
			var extents = new Vector3( box.X * 0.5f * k, box.Y * 0.5f * k, box.Z * 0.5f * k );
			builder.AddCollisionBox( extents, Ue4Convert.Point( box.Center ), rotation );
			added = true;
		}

		foreach ( var sphyl in collision.Sphyls )
		{
			var m = UeMatrix44.FromRotation( sphyl.Rotation );
			var axis = new Vector3( m.M20, -m.M21, m.M22 ).Normal;
			var center = Ue4Convert.Point( sphyl.Center );
			var halfLength = sphyl.Length * 0.5f * k;
			builder.AddCollisionCapsule( center - axis * halfLength, center + axis * halfLength, sphyl.Radius * k );
			added = true;
		}

		foreach ( var convex in collision.Convexes )
		{
			if ( convex.Vertices.Length < 4 ) continue;
			var vertices = new List<Vector3>( convex.Vertices.Length );
			foreach ( var vertex in convex.Vertices )
				vertices.Add( Ue4Convert.Point( vertex ) );
			builder.AddCollisionHull( vertices );
			added = true;
		}

		return added;
	}

	static void ComputeTangents( Vertex[] vertices, uint[] indices )
	{
		var accum = new Vector3[vertices.Length];
		var bitangent = new Vector3[vertices.Length];
		for ( var t = 0; t + 2 < indices.Length; t += 3 )
		{
			var ia = (int)indices[t];
			var ib = (int)indices[t + 1];
			var ic = (int)indices[t + 2];
			if ( (uint)ia >= (uint)vertices.Length || (uint)ib >= (uint)vertices.Length || (uint)ic >= (uint)vertices.Length ) continue;
			var p0 = vertices[ia].Position;
			var e1 = vertices[ib].Position - p0;
			var e2 = vertices[ic].Position - p0;
			var du1 = vertices[ib].Uv - vertices[ia].Uv;
			var du2 = vertices[ic].Uv - vertices[ia].Uv;
			var denom = du1.x * du2.y - du2.x * du1.y;
			if ( MathF.Abs( denom ) < 1e-10f ) continue;
			var r = 1f / denom;
			var sdir = ( e1 * du2.y - e2 * du1.y ) * r;
			var tdir = ( e2 * du1.x - e1 * du2.x ) * r;
			accum[ia] += sdir; accum[ib] += sdir; accum[ic] += sdir;
			bitangent[ia] += tdir; bitangent[ib] += tdir; bitangent[ic] += tdir;
		}
		for ( var i = 0; i < vertices.Length; i++ )
		{
			var n = vertices[i].Normal;
			if ( n.LengthSquared < 1e-12f ) n = Vector3.Up;
			var tangent = accum[i] - n * Vector3.Dot( n, accum[i] );
			if ( tangent.LengthSquared < 1e-12f )
			{
				var axis = MathF.Abs( n.z ) < 0.9f ? Vector3.Up : Vector3.Right;
				tangent = Vector3.Cross( axis, n );
			}
			tangent = tangent.Normal;
			var sign = Vector3.Dot( Vector3.Cross( n, tangent ), bitangent[i] ) < 0 ? -1f : 1f;
			vertices[i].Tangent = new Vector4( tangent.x, tangent.y, tangent.z, sign );
		}
	}

	internal static Material ResolveMaterial( TowerUniteMount host, UeMeshGeometry geometry, string?[] overrides, int slot )
	{
		string? materialPackage = null;
		if ( overrides != null && slot >= 0 && slot < overrides.Length && !string.IsNullOrEmpty( overrides[slot] ) )
			materialPackage = overrides[slot];
		else if ( slot >= 0 && slot < geometry.MaterialPackages.Length )
			materialPackage = geometry.MaterialPackages[slot];

		if ( !string.IsNullOrEmpty( materialPackage ) && materialPackage.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) )
		{
			try
			{
				var loaded = Material.Load( host.MaterialResourcePath( materialPackage ) );
				if ( loaded is { IsError: false } ) return loaded;
			}
			catch ( Exception )
			{
				// Fall back to the mount's solid material below.
			}
		}

		var fallback = Material.Load( "mount://towerunite/default.vmat" );
		if ( fallback is { IsError: false } ) return fallback;
		return Material.Create( host.MaterialResourcePath( geometry.MaterialPackages.FirstOrDefault( p => !string.IsNullOrEmpty( p ) ) ?? "/Game/Default" ), "shaders/towerunite/pbr.shader" );
	}
}
