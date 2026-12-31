using System;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>
/// What is solid in a Havok file: the triangles of a map or of a large object, and the simple shapes of everything that can move.
/// </summary>
static class HavokCollision
{
	/// <summary>
	/// One solid thing, where the file places it. It has triangles, what each of them is made of, and the corners of its simple shapes.
	/// </summary>
	public sealed record Body( string Name )
	{
		public List<Vector3> Vertices { get; } = [];
		public List<int> Indices { get; } = [];
		public List<byte> Kinds { get; } = [];
		public List<List<Vector3>> Hulls { get; } = [];
	}

	/// <summary>How many corners go around a cylinder, and how many shapes can be inside of each other.</summary>
	const int Around = 10, Deepest = 8;

	public static List<Body> Read( byte[] bytes )
	{
		using var file = new HavokFile( bytes );
		var bodies = new List<Body>();
		foreach ( var item in file.OfType( "hkpRigidBody" ) )
		{
			// Three axes and a position. Some pieces of a map are far from where they belong without it
			var at = item.Offset + 368;
			Numerics.Vector3 x = file.Vector3( at ), y = file.Vector3( at + 16 ), z = file.Vector3( at + 32 ), place = file.Vector3( at + 48 );
			var body = new Body( file.Text( item.Offset + 176 ) );
			AddShape( file, file.Follow( item.Offset + 32 ), new( x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, place.X, place.Y, place.Z, 1 ), body );
			bodies.Add( body );
		}

		return bodies;
	}

	static void AddShape( HavokFile file, HavokFile.Item shape, Numerics.Matrix4x4 place, Body body, int depth = 0 )
	{
		if ( depth > Deepest ) throw new InvalidDataException( "Havok shapes nest too deeply" );
		var at = shape.Offset;
		var corners = new List<Numerics.Vector3>();
		switch ( shape.Type )
		{
			case "hkpMoppBvTreeShape":
				AddShape( file, file.Follow( at + 88 ), place, body, depth + 1 );
				return;
			case "hkpConvexTranslateShape":
				AddShape( file, file.Follow( at + 48 ), Numerics.Matrix4x4.CreateTranslation( file.Vector3( at + 64 ) ) * place, body, depth + 1 );
				return;
			case "hkpConvexTransformShape":
				var turn = new Numerics.Quaternion( file.Vector3( at + 80 ), file.Float( at + 92 ) );
				AddShape( file, file.Follow( at + 48 ), Space.Matrix( file.Vector3( at + 64 ), turn, file.Vector3( at + 96 ) ) * place, body, depth + 1 );
				return;
			case "CustomParamStorageExtendedMeshShape" or "hkpStorageExtendedMeshShape":
				AddMesh( file, shape, place, body );
				return;
			case "hkpBoxShape":
				var half = file.Vector3( at + 48 );
				for ( var i = 0; i < 8; i++ ) corners.Add( half * new Numerics.Vector3( (i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1 ) );
				break;
			case "hkpCylinderShape":
				Numerics.Vector3 from = file.Vector3( at + 48 ), to = file.Vector3( at + 64 );
				var along = Numerics.Vector3.Normalize( to - from );
				var side = Numerics.Vector3.Normalize( Numerics.Vector3.Cross( along, MathF.Abs( along.Y ) < 0.9f ? Numerics.Vector3.UnitY : Numerics.Vector3.UnitX ) );
				var other = Numerics.Vector3.Cross( along, side );
				for ( var i = 0; i < Around; i++ )
				{
					var (sin, cos) = MathF.SinCos( i * MathF.Tau / Around );
					var reach = (side * cos + other * sin) * file.Float( at + 40 );
					corners.AddRange( [from + reach, to + reach] );
				}

				break;
			case "hkpSphereShape":
				corners.AddRange( Shapes.Ball.Select( x => new Numerics.Vector3( x.x, x.y, x.z ) * file.Float( at + 32 ) ) );
				break;
			case "hkpConvexVerticesShape":
				// Four corners together: first where all of them are along one axis, then along the next
				var groups = file.Follow( at + 80 );
				var count = file.Int32( at + 96 );
				if ( count < 0 || (count + 3) / 4 > groups.Count ) throw new InvalidDataException( $"Invalid number of corners {count}" );
				for ( var i = 0; i < count; i++ )
				{
					var corner = groups.Offset + i / 4 * 48L + i % 4 * 4;
					corners.Add( new( file.Float( corner ), file.Float( corner + 16 ), file.Float( corner + 32 ) ) );
				}

				break;
			default:
				return;
		}

		body.Hulls.Add( [.. corners.Select( x => Space.Position( Numerics.Vector3.Transform( x, place ) ) )] );
	}

	static void AddMesh( HavokFile file, HavokFile.Item shape, Numerics.Matrix4x4 place, Body body )
	{
		// Each part of the mesh has settings of its own, in the same order
		var storages = file.Follow( shape.Offset + 320 );
		var settings = shape.Type.StartsWith( "Custom" ) ? file.Follow( shape.Offset + 352 ) : default;
		for ( var part = 0; part < storages.Count; part++ )
		{
			var storage = file.Follow( storages.Offset + part * 8L );
			if ( storage.Type != "hkpStorageExtendedMeshShape::MeshSubpartStorage" ) throw new InvalidDataException( $"Unexpected {storage.Type} in a mesh" );

			// The hundreds say something else about it
			var kind = settings.Count == storages.Count ? (byte)((uint)file.Int32( file.Follow( settings.Offset + part * 8L ).Offset + 64 ) % 100) : (byte)0;
			var points = file.Follow( storage.Offset + 16 );
			var first = body.Vertices.Count;
			for ( var i = 0; i < points.Count; i++ )
				body.Vertices.Add( Space.Position( Numerics.Vector3.Transform( file.Vector3( points.Offset + i * 16L ), place ) ) );

			// Each triangle takes four indices, the last of which is unused
			var narrow = file.Follow( storage.Offset + 48 );
			var wide = file.Follow( storage.Offset + 64 );
			var count = narrow.Count > 0 ? narrow.Count : wide.Count;
			int Index( int i ) => narrow.Count > 0 ? file.UInt16( narrow.Offset + i * 2L ) : file.Int32( wide.Offset + i * 4L );

			for ( var i = 0; i + 3 < count; i += 4 )
			{
				int a = Index( i ), b = Index( i + 1 ), c = Index( i + 2 );
				if ( a == b || b == c || a == c || (uint)a >= (uint)points.Count || (uint)b >= (uint)points.Count || (uint)c >= (uint)points.Count ) continue;
				body.Indices.Add( first + a );
				body.Indices.Add( first + b );
				body.Indices.Add( first + c );
				body.Kinds.Add( kind );
			}
		}
	}
}
