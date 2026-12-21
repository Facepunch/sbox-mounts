using System;
using System.Runtime.InteropServices;

namespace Doom;

/// <summary>
/// Collects faces into batches, one per object (the static world, or a movable plane), split by
/// material, then turns each batch into a model with render meshes and a collision mesh.
/// </summary>
partial class MapLoader
{
	// A mounted scene stores paths to generated geometry. Keep the resources alive until it unloads.
	private readonly List<Resource> _geometryResources = [];

	protected override void OnSceneUnloaded() => _geometryResources.Clear();

	private sealed class MeshData
	{
		public readonly List<MapVertex> Vertices = [];
		public readonly List<int> Indices = [];
		public BBox Bounds = new() { Mins = float.MaxValue, Maxs = float.MinValue };
	}

	private sealed class Batch( bool aggregate = false )
	{
		public readonly bool Aggregate = aggregate;
		public bool HasSwitchableLight;
		public readonly Dictionary<(Material Material, (int X, int Y)? Cell), MeshData> Meshes = [];
		public readonly List<Vector3> CollisionVertices = [];
		public readonly List<int> CollisionIndices = [];

		public bool IsEmpty => Meshes.Count == 0 && CollisionIndices.Count == 0;

		public BBox Bounds
		{
			get
			{
				var bounds = new BBox { Mins = float.MaxValue, Maxs = float.MinValue };
				foreach ( var mesh in Meshes.Values ) bounds = bounds.AddBBox( mesh.Bounds );
				foreach ( var v in CollisionVertices ) bounds = bounds.AddPoint( v );
				return bounds;
			}
		}
	}

	/// <summary>
	/// Adds a convex polygon as a triangle fan. Counter-clockwise seen from the front is the front face.
	/// A null material adds collision only.
	/// </summary>
	private static void AddPolygon( Batch batch, Material material, ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector2> uvs,
		Vector3 normal, Vector3 tangent, bool collide, bool reverse, FaceLight light, Vector2 scroll = default, bool translucent = false )
	{
		if ( material is not null )
		{
			batch.HasSwitchableLight |= light.Switchable;
			(int, int)? cell = batch.Aggregate && !translucent && !light.Switchable
				? ((int)MathF.Floor( positions[0].x / 512 ), (int)MathF.Floor( positions[0].y / 512 )) : null;
			var key = (material, cell);
			if ( !batch.Meshes.TryGetValue( key, out var data ) )
				batch.Meshes[key] = data = new MeshData();

			int first = data.Vertices.Count;
			for ( int i = 0; i < positions.Length; i++ )
			{
				data.Vertices.Add( new MapVertex
				{
					Position = positions[i],
					Color = new Color32( 255, 255, 255, 255 ),
					Normal = normal,
					Tangent = new Vector4( tangent, 1 ),
					TexCoord = uvs[i],
					Scroll = scroll,
					LightA = light.A,
					LightB = light.B,
				} );

				data.Bounds = data.Bounds.AddPoint( positions[i] );
			}

			AddFan( data.Indices, first, positions.Length, reverse );
		}

		if ( collide )
		{
			int first = batch.CollisionVertices.Count;
			batch.CollisionVertices.AddRange( positions );
			AddFan( batch.CollisionIndices, first, positions.Length, reverse );
		}
	}

	private static void AddFan( List<int> indices, int first, int count, bool reverse )
	{
		int a = reverse ? first + 2 : first + 1;
		int b = reverse ? first + 1 : first + 2;
		for ( int i = 2; i < count; i++ )
		{
			indices.Add( first );
			indices.Add( a++ );
			indices.Add( b++ );
		}
	}

	/// <summary>
	/// Builds the model, renderer and collider for a batch.
	/// </summary>
	private Vector3 Finish( GameObject go, Batch batch, string name, bool movable )
	{
		if ( batch is null || batch.IsEmpty ) return go.LocalPosition;

		var center = batch.Bounds.Center;
		go.LocalPosition = center;
		var builder = Model.Builder.WithName( name );

		bool regularMeshes = false;
		foreach ( var (key, data) in batch.Meshes )
		{
			var vertices = CollectionsMarshal.AsSpan( data.Vertices );
			for ( int i = 0; i < vertices.Length; i++ )
				vertices[i].Position -= center;

			data.Bounds = new BBox( data.Bounds.Mins - center, data.Bounds.Maxs - center );
			if ( key.Cell.HasValue ) continue;
			regularMeshes = true;
			var mesh = new Mesh( key.Material );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( data.Indices.Count, data.Indices );
			mesh.Bounds = data.Bounds;
			builder.AddMesh( mesh );
		}

		if ( batch.Aggregate )
		{
			int index = 0;
			foreach ( var group in batch.Meshes.Where( pair => pair.Key.Cell.HasValue ).GroupBy( pair => pair.Key.Material, pair => pair.Value ) )
				foreach ( var fragments in group.Chunk( AggregateRenderer.MaxFragments ) )
					AddAggregate( go, $"{name}/aggregate{index++}", group.Key, fragments );
		}

		if ( batch.CollisionIndices.Count > 0 )
		{
			var vertices = CollectionsMarshal.AsSpan( batch.CollisionVertices );
			foreach ( ref var vertex in vertices ) vertex -= center;
			var indices = CollectionsMarshal.AsSpan( batch.CollisionIndices );
			go.Tags.Add( "world" );
			if ( movable )
			{
				builder.AddCollisionMesh( vertices, indices );
			}
			else
			{
				var body = new PhysicsBodyBuilder().AddMesh( vertices, batch.CollisionIndices.Select( i => (uint)i ).ToArray(), [] );
				var collider = go.AddComponent<PhysicsCollider>( false );
				collider.Static = true;
				collider.Physics = PhysicsGroupDescription.Create( $"{name}.vphys", [body] );
				_geometryResources.Add( collider.Physics );
				collider.Enabled = true;
				if ( !regularMeshes ) return center;
			}
			builder.AddTraceMesh( vertices, indices );
		}

		if ( !regularMeshes && !movable ) return center;
		var model = builder.Create();
		_geometryResources.Add( model );

		if ( regularMeshes )
		{
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			if ( batch.HasSwitchableLight ) _switchableLights.Surfaces.Add( renderer );
		}

		if ( movable && batch.CollisionIndices.Count > 0 )
		{
			var collider = go.AddComponent<ModelCollider>( false );
			collider.Static = false;
			collider.Model = model;
			collider.Enabled = true;
		}

		return center;
	}

	private void AddAggregate( GameObject go, string name, Material material, MeshData[] fragments )
	{
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer<MapVertex>( fragments.Sum( f => f.Vertices.Count ) );
		mesh.CreateIndexBuffer( fragments.Sum( f => f.Indices.Count ) );
		mesh.LockVertexBuffer<MapVertex>( buffer =>
		{
			foreach ( var f in fragments )
			{
				CollectionsMarshal.AsSpan( f.Vertices ).CopyTo( buffer );
				buffer = buffer[f.Vertices.Count..];
			}
		} );
		mesh.LockIndexBuffer( buffer =>
		{
			foreach ( var f in fragments )
			{
				CollectionsMarshal.AsSpan( f.Indices ).CopyTo( buffer );
				buffer = buffer[f.Indices.Count..];
			}
		} );

		var bounds = fragments[0].Bounds;
		int vertex = 0, index = 0;
		foreach ( var f in fragments )
		{
			if ( index == 0 )
			{
				mesh.SetVertexRange( 0, f.Vertices.Count );
				mesh.SetIndexRange( 0, f.Indices.Count );
			}
			else mesh.AddSubMesh( material, index, f.Indices.Count, vertex, f.Vertices.Count );
			index += f.Indices.Count;
			vertex += f.Vertices.Count;
			bounds = bounds.AddBBox( f.Bounds );
		}
		mesh.Bounds = bounds;
		var renderer = go.AddComponent<AggregateRenderer>( false );
		renderer.Model = Model.Builder.WithName( name ).WithViewBounds( bounds ).AddMesh( mesh ).Create();
		_geometryResources.Add( renderer.Model );
		renderer.Fragments = fragments.Select( f => new AggregateFragmentInfo( f.Bounds ) ).ToList();
		renderer.Enabled = true;
	}

	[StructLayout( LayoutKind.Sequential )]
	private struct MapVertex
	{
		[VertexLayout.Position]
		public Vector3 Position;

		[VertexLayout.Color]
		public Color32 Color;

		[VertexLayout.Normal]
		public Vector3 Normal;

		[VertexLayout.TexCoord]
		public Vector2 TexCoord;

		[VertexLayout.TexCoord( 1 )]
		public Vector2 Scroll;

		[VertexLayout.Tangent]
		public Vector4 Tangent;

		/// <summary>Sector light effect: (effect, max, min, phase).</summary>
		[VertexLayout.TexCoord( 2 )]
		public Vector4 LightA;

		/// <summary>(bright tics, dark tics, sector id, fake contrast).</summary>
		[VertexLayout.TexCoord( 3 )]
		public Vector4 LightB;
	}
}
