using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DrawCall = Sandbox.Mounting.CompiledModel.DrawCall;

namespace SourceEngine2.Base;

/// <summary>
/// Some games paint overlays into the surface under them before it is lit, so their meshes have no lighting of their own.
/// This finds the surface triangle under each overlay triangle and gives the overlay its lightmap coordinates.
/// </summary>
sealed class SurfaceLightmap
{
	const float CellSize = 32, Coarse = 128, Distance = 0.5f, MinFacing = 0.8f;

	struct Triangle
	{
		public Vector3 A, B, C, Center, Normal;
		public float Distance;
		public Vector2 UvA, UvB, UvC;
	}

	[StructLayout( LayoutKind.Sequential )]
	struct LitVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.TexCoord( 3 )] public Vector2 LightmapUv;
	}

	Triangle[] triangles = new Triangle[1024];
	int count;
	readonly Dictionary<(int, int, int), List<int>> cells = [];
	readonly HashSet<(int, int, int)> coarse = [];

	static (int X, int Y, int Z) Cell( Vector3 p, float size ) => (MathX.FloorToInt( p.x / size ), MathX.FloorToInt( p.y / size ), MathX.FloorToInt( p.z / size ));

	/// <summary>Add an overlay draw. Returns its first triangle, for <see cref="CreateMeshes"/>.</summary>
	public int AddOverlay( DrawCall draw, Transform transform )
	{
		int first = count;
		int added = draw.IndexCount / 3;
		if ( triangles.Length < count + added ) Array.Resize( ref triangles, Math.Max( triangles.Length * 2, count + added ) );
		for ( int i = 0; i < added; i++ )
		{
			ref var t = ref triangles[count];
			t.A = transform.PointToWorld( draw.GetPosition( draw.GetIndex( i * 3 ) ) );
			t.B = transform.PointToWorld( draw.GetPosition( draw.GetIndex( i * 3 + 1 ) ) );
			t.C = transform.PointToWorld( draw.GetPosition( draw.GetIndex( i * 3 + 2 ) ) );
			t.Center = (t.A + t.B + t.C) / 3;
			t.Normal = Vector3.Cross( t.B - t.A, t.C - t.A ).Normal;
			t.Distance = float.MaxValue;
			var cell = Cell( t.Center, CellSize );
			if ( !cells.TryGetValue( cell, out var list ) )
			{
				cells[cell] = list = [];
				coarse.Add( Cell( t.Center, Coarse ) );
			}
			list.Add( count++ );
		}
		return first;
	}

	/// <summary>Use a lightmapped draw for the overlays that lie on it.</summary>
	public void AddSurface( byte[] file, CompiledModel model, DrawCall draw, BBox bounds, Transform transform )
	{
		if ( count == 0 || !Near( bounds.Transform( transform ), Coarse, cell => coarse.Contains( cell ) ) ) return;

		int min = int.MaxValue, max = 0;
		var indices = new int[draw.IndexCount];
		for ( int i = 0; i < indices.Length; i++ )
		{
			indices[i] = draw.GetIndex( i );
			min = Math.Min( min, indices[i] );
			max = Math.Max( max, indices[i] );
		}
		// Merged meshes share buffers, so read positions once each.
		var positions = new Vector3[max - min + 1];
		for ( int i = 0; i < positions.Length; i++ ) positions[i] = transform.PointToWorld( draw.GetPosition( min + i ) );

		Vector2[] uvs = null;
		int uvOffset = 0;
		for ( int i = 0; i + 2 < indices.Length; i += 3 )
		{
			Vector3 a = positions[indices[i] - min], b = positions[indices[i + 1] - min], c = positions[indices[i + 2] - min];
			var lo = Cell( Vector3.Min( a, Vector3.Min( b, c ) ) - Distance, CellSize );
			var hi = Cell( Vector3.Max( a, Vector3.Max( b, c ) ) + Distance, CellSize );
			Vector3 normal = default;
			float area = 0;
			for ( int x = lo.X; x <= hi.X; x++ )
			for ( int y = lo.Y; y <= hi.Y; y++ )
			for ( int z = lo.Z; z <= hi.Z; z++ )
			{
				if ( !cells.TryGetValue( (x, y, z), out var list ) ) continue;
				if ( area == 0 )
				{
					normal = Vector3.Cross( b - a, c - a );
					area = normal.Length;
					if ( area < 1e-6f ) goto next;
					normal /= area;
				}
				foreach ( var index in list )
				{
					ref var t = ref triangles[index];
					var distance = MathF.Abs( Vector3.Dot( t.Center - a, normal ) );
					if ( distance > Distance || distance >= t.Distance || MathF.Abs( Vector3.Dot( normal, t.Normal ) ) < MinFacing ) continue;
					var w = Weights( t.Center, a, b, c, normal, area );
					if ( w.x < -0.001f || w.y < -0.001f || w.z < -0.001f ) continue;
					if ( uvs is null && (uvs = ReadUvs( file, model, draw, out uvOffset )) is null ) return;

					Vector2 uvA = uvs[indices[i] + uvOffset], uvB = uvs[indices[i + 1] + uvOffset], uvC = uvs[indices[i + 2] + uvOffset];
					t.Distance = distance;
					t.UvA = Uv( t.A );
					t.UvB = Uv( t.B );
					t.UvC = Uv( t.C );

					// Stay inside the surface triangle, so that an overhang can't read another chart.
					Vector2 Uv( Vector3 p )
					{
						var v = Vector3.Max( Weights( p, a, b, c, normal, area ), 0 );
						return (uvA * v.x + uvB * v.y + uvC * v.z) / (v.x + v.y + v.z);
					}
				}
			}
			next:;
		}
	}

	static Vector3 Weights( Vector3 p, Vector3 a, Vector3 b, Vector3 c, Vector3 normal, float area )
	{
		var u = Vector3.Dot( Vector3.Cross( c - b, p - b ), normal ) / area;
		var v = Vector3.Dot( Vector3.Cross( a - c, p - c ), normal ) / area;
		return new Vector3( u, v, 1 - u - v );
	}

	static bool Near( BBox bounds, float size, Func<(int, int, int), bool> contains )
	{
		var lo = Cell( bounds.Mins - Distance, size );
		var hi = Cell( bounds.Maxs + Distance, size );
		for ( int x = lo.X; x <= hi.X; x++ )
		for ( int y = lo.Y; y <= hi.Y; y++ )
		for ( int z = lo.Z; z <= hi.Z; z++ )
			if ( contains( (x, y, z) ) ) return true;
		return false;
	}

	LightmapStreams streams;

	// Draws of one file follow each other, and most share its streams.
	Vector2[] ReadUvs( byte[] file, CompiledModel model, DrawCall draw, out int offset )
	{
		if ( streams?.File != file ) streams = new LightmapStreams( file, model );
		return streams.Read( draw, out offset );
	}

	/// <summary>Split an overlay mesh into the part with lightmap coordinates and the part that no lightmapped surface is under.</summary>
	public (Mesh Lit, Mesh Unlit) CreateMeshes( Material material, DrawCall draw, int first, BBox bounds )
	{
		int total = draw.IndexCount / 3;
		var lit = new List<int>( total );
		var unlit = new List<int>();
		for ( int i = 0; i < total; i++ ) (triangles[first + i].Distance < float.MaxValue ? lit : unlit).Add( i );

		Mesh litMesh = null;
		if ( lit.Count > 0 )
		{
			// The engine unpacks the overlay's own vertices.
			var source = Model.Builder.AddMesh( Build( lit ) ).Create();
			var vertices = source.GetVertices();
			var sourceIndices = source.GetIndices();
			var result = new List<LitVertex>( vertices.Length );
			var indices = new List<int>( sourceIndices.Length );
			var shared = new Dictionary<(uint, Vector2), int>();
			for ( int i = 0; i < sourceIndices.Length; i++ )
			{
				ref var t = ref triangles[first + lit[i / 3]];
				var uv = (i % 3) switch { 0 => t.UvA, 1 => t.UvB, _ => t.UvC };
				var index = sourceIndices[i];
				// Neighbours agree on a shared edge up to rounding.
				var key = (index, new Vector2( MathF.Round( uv.x * 262144 ), MathF.Round( uv.y * 262144 ) ));
				if ( !shared.TryGetValue( key, out var vertex ) )
				{
					var v = vertices[index];
					shared[key] = vertex = result.Count;
					result.Add( new LitVertex { Position = v.Position, Normal = v.Normal, Tangent = v.Tangent, TexCoord = new Vector2( v.TexCoord0.x, v.TexCoord0.y ), LightmapUv = uv } );
				}
				indices.Add( vertex );
			}
			litMesh = new Mesh( material ) { Bounds = bounds };
			litMesh.CreateVertexBuffer( result.Count, result );
			litMesh.CreateIndexBuffer( indices.Count, indices );
		}

		return (litMesh, unlit.Count > 0 ? Build( unlit ) : null);

		Mesh Build( List<int> selected )
		{
			var indices = new int[selected.Count * 3];
			for ( int i = 0; i < indices.Length; i++ ) indices[i] = draw.GetIndex( selected[i / 3] * 3 + i % 3 );
			var mesh = draw.CreateMesh( material, indices );
			mesh.Bounds = bounds;
			return mesh;
		}
	}
}
