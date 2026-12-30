using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BlueCastle;

internal sealed class ModelLoader( Item item ) : ResourceLoader<GameMount>
{
	// A render mesh can exceed the physics hull's point budget. Keep the
	// outermost vertex in each face, edge and corner direction of a cube.
	static List<Vector3> CollisionHull( List<Vector3> points )
	{
		var hull = new List<Vector3>( 26 );
		for ( int x = -1; x <= 1; x++ )
			for ( int y = -1; y <= 1; y++ )
				for ( int z = -1; z <= 1; z++ )
				{
					if ( x == 0 && y == 0 && z == 0 ) continue;
					var direction = new Vector3( x, y, z );
					var vertex = points.MaxBy( point => Vector3.Dot( point, direction ) );
					if ( !hull.Contains( vertex ) ) hull.Add( vertex );
				}
		return hull;
	}

	protected override object Load()
	{
		using var stream = Host.Open();
		var bytes = item.Package.Read( stream );
		var model = Model.Builder.WithName( Path );
		var points = new List<Vector3>();

		foreach ( var draw in item.Draws )
		{
			var material = Material.Load( $"mount://{Host.Ident}/materials/items/{item.Name}/{draw.Texture}.vmat" );
			var vertices = new List<SimpleVertex>();
			var indices = new List<int>();
			var local = new Dictionary<int, int>();
			int first = points.Count;

			int Vertex( int id )
			{
				if ( local.TryGetValue( id, out int index ) ) return index;

				var (x, y, z) = draw.Point( bytes, id );
				var (nx, ny, nz) = draw.Direction( bytes, id );
				var (u, v) = draw.TexCoord( bytes, id );

				// Y-up metres to Z-up inches
				var position = new Vector3( z, x, y ) * 39.37007874f;
				var normal = new Vector3( nz, nx, ny ).Normal;
				var tangent = Vector3.Cross( MathF.Abs( normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up, normal ).Normal;

				index = vertices.Count;
				local.Add( id, index );
				vertices.Add( new SimpleVertex( position, normal, tangent, new Vector2( u, v ) ) );
				points.Add( position );
				return index;
			}

			foreach ( var (a, b, c) in draw.Triangles( bytes ) )
			{
				indices.Add( Vertex( a ) );
				indices.Add( Vertex( b ) );
				indices.Add( Vertex( c ) );
			}

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray() );
			mesh.CreateIndexBuffer( indices.Count, indices.ToArray() );
			mesh.Bounds = BBox.FromPoints( points.GetRange( first, vertices.Count ) );
			model.AddMesh( mesh );
		}

		model.AddCollisionHull( CollisionHull( points ) );
		return model.Create();
	}
}
