using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Sandbox;

namespace Prey;

/// <summary>Makes coral's sheets, filaments and joints into meshes.</summary>
internal sealed class CoralMesh
{
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord0;
		[VertexLayout.TexCoord] public Vector2 TexCoord1;
	}

	/// <summary>How much of the glow's pattern goes on each length of the strands', as in the game.</summary>
	const float GlowAlong = 0.4f;

	readonly List<Vertex> vertices = new();
	readonly List<int> indices = new();

	public BBox Bounds { get; private set; }
	public int Triangles => indices.Count / 3;
	public bool Empty => indices.Count == 0;

	/// <summary>A block of the map's worth of coral: its sheets, and its filaments and joints. Fine ones are only seen from near by.</summary>
	internal sealed record Chunk( bool Fine, float Span, BBox Bounds, CoralMesh Sheets, CoralMesh Flesh );

	/// <summary>Everything, split up by where it is and how large it is. Any thread.</summary>
	internal sealed class Parts( float smallest, float least )
	{
		readonly Dictionary<(int Size, bool Fine, int, int, int), (CoralMesh Sheets, CoralMesh Flesh)> all = new();

		(CoralMesh Sheets, CoralMesh Flesh) At( Vector3 at, float span, bool fine )
		{
			int large = Math.Clamp( (int)MathF.Round( MathF.Log2( MathF.Max( span / smallest, 1 ) ) ), 0, 8 );
			float size = MathF.Max( SpanOf( large ) * 5, least );
			var key = (large, fine, (int)MathF.Floor( at.x / size ), (int)MathF.Floor( at.y / size ), (int)MathF.Floor( at.z / size ));
			if ( !all.TryGetValue( key, out var part ) )
				all[key] = part = (new CoralMesh(), new CoralMesh());
			return part;
		}

		float SpanOf( int large ) => smallest * MathF.Pow( 2, large );

		public void Add( in CoralStrand strand, float span ) => At( strand.Path[strand.Path.Length / 2], span, true ).Sheets.Add( strand );
		public void Add( in CoralTube tube, float span, bool fine ) => At( tube.Path[tube.Path.Length / 2], span, fine ).Flesh.Add( tube );
		public void Add( in CoralKnot knot, int seed ) => At( knot.Position, knot.Span, false ).Flesh.AddLump( knot.Position, knot.Radius, seed, knot.Large ? 18 : 8 );

		public List<Chunk> Finish()
		{
			var chunks = new List<Chunk>();
			foreach ( var (key, (sheets, flesh)) in all.OrderBy( x => x.Key ) )
			{
				sheets.Measure();
				flesh.Measure();
				if ( !sheets.Empty || !flesh.Empty )
					chunks.Add( new Chunk( key.Fine, SpanOf( key.Size ), sheets.Empty ? flesh.Bounds : flesh.Empty ? sheets.Bounds : sheets.Bounds.AddBBox( flesh.Bounds ), sheets, flesh ) );
			}
			return chunks;
		}
	}

	public void Measure()
	{
		if ( vertices.Count > 0 )
			Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) );
	}

	/// <summary>Has it all as seen from a point.</summary>
	public void Move( Vector3 by )
	{
		for ( int i = 0; i < vertices.Count; i++ )
			vertices[i] = vertices[i] with { Position = vertices[i].Position + by };
		Bounds = Bounds.Translate( by );
	}

	public void Add( in CoralStrand strand )
	{
		int first = vertices.Count, count = strand.Path.Length;
		for ( int i = 0; i < count; i++ )
		{
			var ahead = (strand.Path[Math.Min( i + 1, count - 1 )] - strand.Path[Math.Max( i - 1, 0 )]).Normal;
			var normal = strand.Side[i].Cross( ahead ).Normal;
			for ( int s = 0; s < 2; s++ )
			{
				vertices.Add( new Vertex
				{
					Position = strand.Path[i] + strand.Side[i] * strand.Half[i] * (s * 2 - 1),
					Normal = normal,
					Tangent = new Vector4( ahead, 1 ),
					TexCoord0 = new Vector2( strand.Along[i], s ),
					TexCoord1 = new Vector2( strand.Along[i] * GlowAlong, s ),
				} );
			}
			if ( i == 0 )
				continue;
			int at = first + i * 2;
			indices.AddRange( new[] { at - 2, at - 1, at, at, at - 1, at + 1 } );
		}
	}

	public void Add( in CoralTube tube )
	{
		int first = vertices.Count, sides = tube.Sides;
		for ( int i = 0; i < tube.Path.Length; i++ )
		{
			var up = tube.Ahead[i].Cross( tube.Across[i] );
			for ( int s = 0; s < sides; s++ )
			{
				float around = (float)s / sides;
				var (sin, cos) = MathF.SinCos( around * MathF.Tau );
				var normal = tube.Across[i] * cos + up * sin;
				// There and back again, so that it has no seam
				float v = tube.Row + 0.5f - MathF.Abs( around - 0.5f );
				vertices.Add( new Vertex
				{
					Position = tube.Path[i] + normal * tube.Radius[i],
					Normal = normal,
					Tangent = new Vector4( tube.Ahead[i], 1 ),
					TexCoord0 = new Vector2( tube.Along[i], around ),
					TexCoord1 = new Vector2( tube.Along[i] * GlowAlong, v ),
				} );
				if ( i == 0 )
					continue;
				int at = first + i * sides, a = at - sides + s, b = at - sides + (s + 1) % sides, c = at + s, d = at + (s + 1) % sides;
				indices.Add( a ); indices.Add( b ); indices.Add( c );
				indices.Add( b ); indices.Add( d ); indices.Add( c );
			}
		}
	}

	/// <summary>A ball that isn't quite one.</summary>
	public void AddLump( Vector3 center, float radius, int seed, int across )
	{
		int first = vertices.Count, down = across * 5 / 8;
		for ( int y = 0; y <= down; y++ )
		{
			var (sin, cos) = MathF.SinCos( MathF.PI * y / down );
			for ( int x = 0; x <= across; x++ )
			{
				var (s, c) = MathF.SinCos( MathF.Tau * x / across );
				var normal = new Vector3( c * sin, s * sin, cos );
				vertices.Add( new Vertex
				{
					Position = center + normal * radius * (0.8f + 0.12f * MathF.Sin( normal.x * 5 + seed ) + 0.12f * MathF.Sin( normal.y * 6 + seed * 2 ) + 0.1f * MathF.Sin( normal.z * 5 + normal.x * 3 + seed * 3 )),
					Normal = normal,
					Tangent = new Vector4( -s, c, 0, 1 ),
					TexCoord0 = new Vector2( (float)x / across, (float)y / down ),
					TexCoord1 = new Vector2( (float)x / across * 0.4f + seed * 0.37f % 1, (float)y / down ),
				} );
				if ( x == 0 || y == 0 )
					continue;
				int at = first + y * (across + 1) + x, up = at - across - 1;
				indices.AddRange( new[] { up - 1, at - 1, up, up, at - 1, at } );
			}
		}
	}

	/// <summary>Main thread only.</summary>
	public Mesh Create( Material material )
	{
		var mesh = new Mesh( material, MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = Bounds;
		return mesh;
	}
}
