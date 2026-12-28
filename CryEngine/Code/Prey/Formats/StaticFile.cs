using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Prey.Formats;

// In here, so that these come before s&box's own types of the same names
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Matrix4x4 = System.Numerics.Matrix4x4;

/// <summary>A model of the station (.cgf), in metres: what's drawn, and the simple shapes that are solid.</summary>
internal sealed class StaticFile
{
	public struct Vertex
	{
		public Vector3 Position, Normal, Tangent;
		/// <summary>Which way the bitangent goes: along the cross product of normal and tangent, or against it.</summary>
		public float Side;
		public Vector2 Uv;
	}

	/// <summary>What of the model has one material.</summary>
	public sealed record Piece( int Material, Vertex[] Vertices, int[] Indices );

	/// <summary>Something solid: a ball or a capsule when it has a radius, a mesh when it has triangles, and otherwise the hull of its points.</summary>
	public sealed record Solid( Vector3[] Points, float Radius, int[] Triangles );

	public string Material { get; private set; }
	public List<Piece> Pieces { get; } = new();
	public List<Solid> Solids { get; } = new();

	const int Node = 0x100B, MaterialName = 0x1014, Physics = 0x1018;
	const int Positions = 0, Normals = 1, Uvs = 2, IndexStream = 5, Pairs = 6;

	public static StaticFile Read( byte[] data, bool moves = false )
	{
		var file = new ChunkFile( data );
		var model = new StaticFile();
		var chunks = new Dictionary<int, ChunkFile.Chunk>();
		foreach ( var chunk in file.Chunks )
		{
			chunks[chunk.Id] = chunk;
			// The first is the model's, and the ones after it are the parts of that
			if ( chunk.Type == MaterialName )
				model.Material ??= Text( data, chunk.Offset, 128 );
		}

		// Where the only thing in a model was in the scene it was made in doesn't count, except where it moves. The rest goes along with it
		var seen = file.Chunks.Where( x => x.Type == Node && !Text( data, x.Offset, 64 ).StartsWith( "$", StringComparison.Ordinal ) && chunks.TryGetValue( file.I32( x.Offset + 64 ), out var mesh ) && mesh.Type == ChunkFile.Mesh ).ToArray();
		if ( moves || seen.Length != 1 || !Matrix4x4.Invert( Place( file, chunks, seen[0], 0 ), out var back ) )
			back = Matrix4x4.Identity;

		var placed = new List<(int Index, ChunkFile.Chunk Physics)>();
		foreach ( var node in file.Chunks.Where( x => x.Type == Node ) )
		{
			if ( !chunks.TryGetValue( file.I32( node.Offset + 64 ), out var mesh ) || mesh.Type != ChunkFile.Mesh )
				continue;
			var place = seen.Length == 1 && node == seen[0] && !moves ? Matrix4x4.Identity : Place( file, chunks, node, 0 ) * back;
			var name = Text( data, node.Offset, 64 );
			// Simpler ones for far away are in there under this name
			if ( !name.StartsWith( "$", StringComparison.Ordinal ) )
				model.AddPieces( file, chunks, mesh, place );
			if ( !chunks.TryGetValue( file.I32( mesh.Offset + 0x5C ), out var physics ) || physics.Type != Physics )
				continue;
			int before = model.Solids.Count;
			model.AddSolid( file, physics, place );
			if ( model.Solids.Count > before && !place.IsIdentity )
				placed.Add( (before, physics) );
		}
		if ( model.Pieces.Count == 0 )
			return model;

		// A few have what's solid of them where it belongs already, and going by its node it'd be metres away from the rest
		var (least, most) = (new Vector3( float.MaxValue ), new Vector3( float.MinValue ));
		foreach ( var vertex in model.Pieces.SelectMany( x => x.Vertices ) )
			(least, most) = (Vector3.Min( least, vertex.Position ), Vector3.Max( most, vertex.Position ));
		float Beyond( Solid solid ) => solid.Points.Average( x => Vector3.Distance( x, Vector3.Clamp( x, least, most ) ) );
		foreach ( var (index, physics) in placed )
		{
			var plain = new StaticFile();
			plain.AddSolid( file, physics, Matrix4x4.Identity );
			if ( Beyond( plain.Solids[0] ) + 0.25f < Beyond( model.Solids[index] ) )
				model.Solids[index] = plain.Solids[0];
		}
		// And a few have some that's nowhere near them, with nothing there to be seen
		model.Solids.RemoveAll( x => x.Points.Min( y => Vector3.Distance( y, Vector3.Clamp( y, least, most ) ) ) > 5 );
		return model;
	}

	/// <summary>Where the joints of a model that moves (.cga) are, by name. Other things get attached to those.</summary>
	public static Dictionary<string, Matrix4x4> Joints( byte[] data )
	{
		var file = new ChunkFile( data );
		var chunks = new Dictionary<int, ChunkFile.Chunk>();
		foreach ( var chunk in file.Chunks )
			chunks[chunk.Id] = chunk;
		var joints = new Dictionary<string, Matrix4x4>( StringComparer.OrdinalIgnoreCase );
		foreach ( var node in file.Chunks.Where( x => x.Type == Node ) )
			joints.TryAdd( Text( data, node.Offset, 64 ), Place( file, chunks, node, 0 ) );
		return joints;
	}

	/// <summary>Where a node is in the model. Those of its parents come on top of its own.</summary>
	static Matrix4x4 Place( ChunkFile file, Dictionary<int, ChunkFile.Chunk> chunks, ChunkFile.Chunk node, int depth )
	{
		int o = node.Offset + 0x54;
		float F( int i ) => file.F32( o + i * 4 );
		// Moves are in centimetres
		var own = new Matrix4x4( F( 0 ), F( 1 ), F( 2 ), 0, F( 4 ), F( 5 ), F( 6 ), 0, F( 8 ), F( 9 ), F( 10 ), 0, F( 12 ) / 100, F( 13 ) / 100, F( 14 ) / 100, 1 );
		return depth < 8 && chunks.TryGetValue( file.I32( node.Offset + 68 ), out var parent ) && parent.Type == Node ? own * Place( file, chunks, parent, depth + 1 ) : own;
	}

	void AddPieces( ChunkFile file, Dictionary<int, ChunkFile.Chunk> chunks, ChunkFile.Chunk mesh, Matrix4x4 place )
	{
		int count = file.I32( mesh.Offset + 8 ), indices = file.I32( mesh.Offset + 12 );
		if ( count <= 0 || indices <= 0 || !chunks.TryGetValue( file.I32( mesh.Offset + 20 ), out var subsets ) || subsets.Type != ChunkFile.Subsets )
			return;

		(int From, int Size) Stream( int type )
		{
			if ( !chunks.TryGetValue( file.I32( mesh.Offset + 28 + type * 4 ), out var stream ) || stream.Type != ChunkFile.DataStream )
				return (-1, 0);
			if ( file.I32( stream.Offset + 8 ) < (type == IndexStream ? indices : count) )
				throw new InvalidDataException( "Vertex data of different lengths" );
			return (stream.Offset + 24, file.I32( stream.Offset + 12 ));
		}

		var (points, pointSize) = Stream( Positions );
		var (normals, _) = Stream( Normals );
		var (uvs, _) = Stream( Uvs );
		var (pairs, pairSize) = Stream( Pairs );
		var (order, orderSize) = Stream( IndexStream );
		if ( points < 0 || normals < 0 || order < 0 )
			return;

		var numbers = new int[count];
		int parts = file.I32( subsets.Offset + 4 );
		for ( int p = 0; p < parts; p++ )
		{
			int o = subsets.Offset + 16 + p * 36;
			int first = file.I32( o ), length = file.I32( o + 4 ), material = file.I32( o + 16 );
			if ( length < 3 || first < 0 || first + length > indices )
				continue;

			Array.Fill( numbers, -1 );
			var vertices = new List<Vertex>();
			var triangles = new int[length - length % 3];
			for ( int i = 0; i < triangles.Length; i++ )
			{
				int from = orderSize == 2 ? file.U16( order + (first + i) * 2 ) : file.I32( order + (first + i) * 4 );
				if ( from >= count )
					throw new InvalidDataException( "A triangle without a corner" );
				if ( numbers[from] < 0 )
				{
					numbers[from] = vertices.Count;
					int at = points + from * pointSize;
					var vertex = new Vertex
					{
						Position = Vector3.Transform( pointSize == 12 ? new Vector3( file.F32( at ), file.F32( at + 4 ), file.F32( at + 8 ) ) : new Vector3( file.F16( at ), file.F16( at + 2 ), file.F16( at + 4 ) ), place ),
						Normal = Straight( new Vector3( file.F32( normals + from * 12 ), file.F32( normals + from * 12 + 4 ), file.F32( normals + from * 12 + 8 ) ), place, Vector3.UnitZ ),
						Tangent = Vector3.UnitX,
						Side = 1,
					};
					if ( uvs >= 0 )
						vertex.Uv = new Vector2( file.F32( uvs + from * 8 ), file.F32( uvs + from * 8 + 4 ) );
					if ( pairs >= 0 && pairSize == 16 )
					{
						int t = pairs + from * 16;
						vertex.Tangent = Straight( new Vector3( file.I16( t ), file.I16( t + 2 ), file.I16( t + 4 ) ) / 32767f, place, Vector3.UnitX );
						vertex.Side = file.I16( t + 6 ) < 0 ? -1 : 1;
					}
					vertices.Add( vertex );
				}
				triangles[i] = numbers[from];
			}
			Pieces.Add( new Piece( material, vertices.ToArray(), triangles ) );
		}
	}

	static Vector3 Straight( Vector3 way, Matrix4x4 place, Vector3 otherwise )
	{
		way = Vector3.TransformNormal( way, place );
		float length = way.Length();
		return length > 0.0001f ? way / length : otherwise;
	}

	void AddSolid( ChunkFile file, ChunkFile.Chunk chunk, Matrix4x4 place )
	{
		const int Box = 0, Mesh = 1, Ball = 4, Cylinder = 5, Capsule = 6;
		int at = chunk.Offset + 0x60;
		Vector3 V( int o ) => new( file.F32( o ), file.F32( o + 4 ), file.F32( o + 8 ) );
		switch ( file.I32( chunk.Offset + 0x5C ) )
		{
			case Box:
				var (x, y, z) = (V( at ), V( at + 12 ), V( at + 24 ));
				var (middle, half) = (V( at + 40 ), V( at + 52 ));
				var corners = new Vector3[8];
				for ( int i = 0; i < 8; i++ )
					corners[i] = Vector3.Transform( middle + x * ((i & 1) == 0 ? half.X : -half.X) + y * ((i & 2) == 0 ? half.Y : -half.Y) + z * ((i & 4) == 0 ? half.Z : -half.Z), place );
				Solids.Add( new Solid( corners, 0, null ) );
				break;

			case Ball:
				Solids.Add( new Solid( new[] { Vector3.Transform( V( at ), place ) }, file.F32( at + 12 ) * Vector3.TransformNormal( Vector3.UnitX, place ).Length(), null ) );
				break;

			case Cylinder:
			case Capsule:
				var (center, axis) = (V( at ), V( at + 12 ));
				float radius = file.F32( at + 24 ), reach = file.F32( at + 28 );
				if ( file.I32( chunk.Offset + 0x5C ) == Capsule )
				{
					Solids.Add( new Solid( new[] { Vector3.Transform( center - axis * reach, place ), Vector3.Transform( center + axis * reach, place ) }, radius * Vector3.TransformNormal( axis, place ).Length(), null ) );
					break;
				}
				const int Sides = 12;
				var side = Vector3.Normalize( Vector3.Cross( axis, MathF.Abs( axis.Z ) < 0.9f ? Vector3.UnitZ : Vector3.UnitX ) );
				var other = Vector3.Cross( axis, side );
				var rings = new Vector3[Sides * 2];
				for ( int i = 0; i < Sides; i++ )
				{
					float turn = MathF.Tau * i / Sides;
					var rim = (side * MathF.Cos( turn ) + other * MathF.Sin( turn )) * radius;
					rings[i] = Vector3.Transform( center + rim + axis * reach, place );
					rings[i + Sides] = Vector3.Transform( center + rim - axis * reach, place );
				}
				Solids.Add( new Solid( rings, 0, null ) );
				break;

			case Mesh:
				int count = file.I32( at ), triangles = file.I32( at + 4 );
				at += 16;
				// Some say which of the drawn corners theirs are, and which triangles
				if ( file.Data[at++] != 0 )
					at += count * 2;
				if ( file.Data[at++] != 0 )
					at += triangles * 2;
				var points = new Vector3[count];
				for ( int i = 0; i < count; i++ )
					points[i] = Vector3.Transform( V( at + i * 12 ), place );
				at += count * 12;
				var indices = new int[triangles * 3];
				for ( int i = 0; i < indices.Length; i++ )
				{
					indices[i] = file.U16( at + i * 2 );
					if ( indices[i] >= count )
						throw new InvalidDataException( "A solid triangle without a corner" );
				}
				if ( indices.Length > 0 )
					Solids.Add( new Solid( points, 0, indices ) );
				break;
		}
	}

	static string Text( byte[] data, int at, int most )
	{
		int end = at;
		while ( end < at + most && end < data.Length && data[end] != 0 )
			end++;
		return System.Text.Encoding.UTF8.GetString( data, at, end - at );
	}
}
