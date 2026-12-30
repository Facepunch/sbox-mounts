using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.ChaosTheory;

internal sealed class ModelLoader( StaticMesh item ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var stream = Host.Open();
		return Build( Host, stream, item, Path, false, null, standalone: true );
	}

	internal static Model Build( GameMount host, Stream stream, StaticMesh item, string name, bool mirrored, Material untextured, VersusLoader versus = null, bool standalone = false )
	{
		var bytes = item.Read( stream );
		var model = Model.Builder.WithName( name );
		var vertices = new SimpleVertex[item.VertexCount];
		var positions = new Vector3[vertices.Length];
		var collision = new List<int>();

		bool proxy = item.Name.EndsWith( "_col" );
		// Some attachments have a pivot far outside the object. Bring standalone
		// props back within reach, preserving authored origins in the scene.
		var center = standalone && item.Bounds.Center.Length > item.Bounds.Size.Length * 1.5f
			? MapLoader.Convert( item.Bounds.Center ) : Vector3.Zero;
		// Flip UE's Y axis, including the packed normal and tangent.
		Vector3 Direction( int at ) => new Vector3( bytes[at + 2] - 127.5f, 127.5f - bytes[at + 1], bytes[at] - 127.5f ).Normal;
		for ( int i = 0; i < vertices.Length; i++ )
		{
			int p = i * (item.UvOffset != 0 ? 24 : StaticMesh.Stride);
			var position = new Vector3( BitConverter.ToSingle( bytes, p ), -BitConverter.ToSingle( bytes, p + 4 ),
				BitConverter.ToSingle( bytes, p + 8 ) ) * MapLoader.Unit - center;
			if ( !float.IsFinite( position.LengthSquared ) ) throw new InvalidDataException( "Invalid static mesh vertex." );

			positions[i] = position;
			if ( item.UvOffset != 0 )
			{
				// Versus stores full floating point normals and a separate UV stream.
				int at = item.UvOffset + i * 8;
				var uv = new Vector2( BitConverter.ToSingle( bytes, at ), BitConverter.ToSingle( bytes, at + 4 ) );
				var normal = new Vector3( BitConverter.ToSingle( bytes, p + 12 ), -BitConverter.ToSingle( bytes, p + 16 ),
					BitConverter.ToSingle( bytes, p + 20 ) ).Normal;
				var tangent = Vector3.Cross( MathF.Abs( normal.z ) < 0.99f ? Vector3.Up : Vector3.Forward, normal ).Normal;
				vertices[i] = new SimpleVertex( position, normal, tangent, uv );
			}
			else
			{
				var uv = new Vector2( BitConverter.ToInt16( bytes, p + 12 ), BitConverter.ToInt16( bytes, p + 14 ) ) / 2048f;
				vertices[i] = new SimpleVertex( position, Direction( p + 24 ), Direction( p + 16 ), uv );
			}
		}

		var bounds = BBox.FromPoints( positions );
		foreach ( var section in item.Sections )
		{
			var indices = new List<int>();
			foreach ( var (a, b, c) in section.Triangles( bytes, item.IndexOffset ) )
			{
				if ( a >= vertices.Length || b >= vertices.Length || c >= vertices.Length )
					throw new InvalidDataException( "Invalid static mesh index." );
				var normal = Vector3.Cross( positions[b] - positions[a], positions[c] - positions[a] );
				if ( normal.LengthSquared < 1e-10f ) continue;

				// Negative scale reverses the side tested by a triangle collider.
				collision.Add( a );
				collision.Add( mirrored ? c : b );
				collision.Add( mirrored ? b : c );
				if ( proxy )
				{
					// Some one-sided collision sheets face away from their
					// authored normals. Support the intended side as well.
					bool Opposed( int i ) => Vector3.Dot( normal.Normal, Direction( i * StaticMesh.Stride + 24 ) ) < -0.97f;
					if ( Opposed( a ) && Opposed( b ) && Opposed( c ) )
					{
						collision.Add( a );
						collision.Add( mirrored ? b : c );
						collision.Add( mirrored ? c : b );
					}
				}
				indices.Add( a );
				indices.Add( b );
				indices.Add( c );
			}
			if ( indices.Count == 0 ) continue;

			var material = versus is not null ? versus.Surface( section.Surface ) :
				section.Surface is not null && host.Catalog.Surfaces.ContainsKey( section.Surface )
				? Material.Load( $"mount://{host.Ident}/materials/{section.Surface}.vmat" )
				: untextured;
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices.ToArray() );
			mesh.Bounds = bounds;
			model.AddMesh( mesh );
		}

		if ( collision.Count == 0 ) throw new InvalidDataException( "Empty static mesh." );
		model.AddCollisionMesh( positions, collision.ToArray() );
		return model.Create();
	}
}
