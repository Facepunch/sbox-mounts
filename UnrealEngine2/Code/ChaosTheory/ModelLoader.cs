using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.ChaosTheory;

internal sealed class ModelLoader( FurnitureMesh item ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var stream = Host.Open();
		var bytes = item.Read( stream );
		var model = Model.Builder.WithName( Path );
		var vertices = new SimpleVertex[item.VertexCount];
		var positions = new Vector3[vertices.Length];
		var collision = new List<int>();

		// Flip UE's Y axis, including the packed normal and tangent.
		Vector3 Direction( int at ) => new Vector3( bytes[at + 2] - 127.5f, 127.5f - bytes[at + 1], bytes[at] - 127.5f ).Normal;
		for ( int i = 0; i < vertices.Length; i++ )
		{
			int p = i * FurnitureMesh.Stride;
			var position = new Vector3( BitConverter.ToSingle( bytes, p ), -BitConverter.ToSingle( bytes, p + 4 ),
				BitConverter.ToSingle( bytes, p + 8 ) ) * 0.41f;
			if ( !float.IsFinite( position.LengthSquared ) ) throw new InvalidDataException( "Invalid furniture vertex." );

			var uv = new Vector2( BitConverter.ToInt16( bytes, p + 12 ), BitConverter.ToInt16( bytes, p + 14 ) ) / 2048f;
			positions[i] = position;
			vertices[i] = new SimpleVertex( position, Direction( p + 24 ), Direction( p + 16 ), uv );
		}

		var bounds = BBox.FromPoints( positions );
		foreach ( var section in item.Sections )
		{
			var indices = new List<int>();
			foreach ( var (a, b, c) in section.Triangles( bytes, item.IndexOffset ) )
			{
				if ( a >= vertices.Length || b >= vertices.Length || c >= vertices.Length )
					throw new InvalidDataException( "Invalid furniture index." );
				if ( Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] ).LengthSquared < 1e-10f ) continue;

				indices.Add( a );
				indices.Add( b );
				indices.Add( c );
			}
			if ( indices.Count == 0 ) throw new InvalidDataException( "Empty furniture section." );

			var material = Material.Load( $"mount://{Host.Ident}/materials/{section.Surface}.vmat" );
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices.ToArray() );
			mesh.Bounds = bounds;
			model.AddMesh( mesh );
			collision.AddRange( indices );
		}

		// Static furniture includes shelves, open frames and flat carpets.
		model.AddCollisionMesh( positions, collision.ToArray() );
		return model.Create();
	}
}
