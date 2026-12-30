using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.ChaosTheory;

internal static class WorldLoader
{
	sealed class Batch
	{
		internal readonly List<SimpleVertex> Vertices = new();
		internal readonly List<Vector3> Points = new();
		internal readonly List<int> Indices = new();
	}

	internal static Model Build( GameMount host, BspWorld world, Vector3 center, string name, VersusLoader versus )
	{
		var groups = new Dictionary<string, Batch>();
		foreach ( var polygon in world.Nodes )
		{
			if ( polygon.Count < 3 ) continue;
			var surface = world.Surfaces[polygon.Surface];
			if ( surface.Material is null ) continue;
			int width = 1, height = 1;
			if ( versus is null )
			{
				var image = host.Catalog.Surfaces[surface.Material].Texture;
				width = image?.Image.Width ?? 1;
				height = image?.Image.Height ?? 1;
			}
			else if ( versus.Assets.Images.TryGetValue( surface.Material, out var image ) )
			{
				width = image.Width;
				height = image.Height;
			}
			if ( !groups.TryGetValue( surface.Material, out var batch ) ) groups[surface.Material] = batch = new();

			var normal = MapLoader.Flip( world.Vectors[surface.Normal] ).Normal;
			var u = world.Vectors[surface.U] / width;
			var v = world.Vectors[surface.V] / height;
			int first = batch.Points.Count;
			for ( int j = 0; j < polygon.Count; j++ )
			{
				var point = world.Points[world.Vertices[polygon.First + j]];
				var delta = point - world.Points[surface.Origin];
				var uv = new Vector2( Vector3.Dot( delta, u ), Vector3.Dot( delta, v ) );
				var position = MapLoader.Convert( point - center );
				batch.Points.Add( position );
				batch.Vertices.Add( new SimpleVertex( position, normal, MapLoader.Flip( u ).Normal, uv ) );
				if ( j < 2 ) continue;

				// Fan triangulation, facing the normal after the handedness change.
				int b = first + j - 1, c = first + j;
				var cross = Vector3.Cross( batch.Points[b] - batch.Points[first], position - batch.Points[first] );
				if ( cross.LengthSquared < 1e-10f ) continue;
				if ( Vector3.Dot( cross, normal ) < 0 ) (b, c) = (c, b);
				batch.Indices.Add( first );
				batch.Indices.Add( b );
				batch.Indices.Add( c );
			}
		}

		var builder = Model.Builder.WithName( name );
		foreach ( var (material, batch) in groups )
		{
			if ( batch.Indices.Count == 0 ) continue;
			var points = batch.Points.ToArray();
			var indices = batch.Indices.ToArray();
			builder.AddCollisionMesh( points, indices );
			if ( material.StartsWith( "opsatmap_tex/" ) ) continue; // In-game map overlay
			var mesh = new Mesh( versus?.Surface( material ) ?? Material.Load( $"mount://{host.Ident}/materials/{material}.vmat" ) );
			mesh.CreateVertexBuffer( batch.Vertices.Count, batch.Vertices.ToArray() );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = BBox.FromPoints( points );
			builder.AddMesh( mesh );
		}

		return builder.Create();
	}
}
