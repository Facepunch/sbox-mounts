using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace REEngine.DeadRising;

internal sealed class ModelLoader( ItemCatalog.Model item ) : ResourceLoader<GameMount>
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
		var file = new AssetData( item.Entry.Read( Host.Open ) );
		var model = Model.Builder.WithName( Path );
		var positions = new List<Vector3>();

		foreach ( var section in item.Mesh.Sections )
		{
			var surface = item.Surfaces[section.Material].Path;
			var material = Material.Load( $"mount://{Host.Ident}/materials/{surface}.vmat" );
			var vertices = new List<SimpleVertex>();
			var indices = new int[section.Count];
			var local = new Dictionary<int, int>();
			int start = positions.Count;

			for ( int i = 0; i < indices.Length; ++i )
			{
				int id = section.Vertex + file.U16( section.Index + i * 2 );
				if ( !local.TryGetValue( id, out int index ) )
				{
					index = vertices.Count;
					local.Add( id, index );
					var vertex = ReadVertex( item.Mesh, file.Bytes, id );
					vertices.Add( vertex );
					positions.Add( vertex.position );
				}
				indices[i] = index;
			}

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray() );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = BBox.FromPoints( positions.GetRange( start, vertices.Count ) );
			model.AddMesh( mesh );
		}

		model.AddCollisionHull( CollisionHull( positions ) );
		return model.Create();
	}

	internal static SimpleVertex ReadVertex( ItemMesh mesh, byte[] data, int id )
	{
		if ( id >= mesh.VertexCount ) throw new InvalidDataException( "Invalid item vertex" );

		// RE Engine is Y-up in metres. The same axis permutation applies
		// to normals and tangents but only positions change units.
		const float inchesPerMetre = 39.37007874f;
		int p = mesh.Positions + id * 12;
		int n = mesh.Normals + id * 8;
		int uv = mesh.TexCoords + id * 4;
		var position = new Vector3( BitConverter.ToSingle( data, p + 8 ),
			BitConverter.ToSingle( data, p ), BitConverter.ToSingle( data, p + 4 ) );
		var texCoord = new Vector2( (float)BitConverter.ToHalf( data, uv ), (float)BitConverter.ToHalf( data, uv + 2 ) );
		if ( !float.IsFinite( position.LengthSquared ) || !float.IsFinite( texCoord.LengthSquared ) )
			throw new InvalidDataException( "Invalid item coordinates" );

		Vector3 Direction( int at ) => new Vector3( (sbyte)data[at + 2], (sbyte)data[at], (sbyte)data[at + 1] ).Normal;
		return new SimpleVertex( position * inchesPerMetre, Direction( n ), Direction( n + 4 ), texCoord );
	}
}
