using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Sandbox;

namespace Prey;

/// <summary>Makes coral's sheets, filaments and joints into meshes.</summary>
internal sealed class CoralMesh
{
	/// <summary>One corner, as the coral's own shader has it: what each number means depends on what it's a corner of.</summary>
	[StructLayout( LayoutKind.Sequential )]
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;

		/// <summary>Which way a filament goes, or a veil faces.</summary>
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;

		/// <summary>How far along it is and which side of it, or which corner.</summary>
		[VertexLayout.TexCoord] public Vector2 TexCoord0;

		/// <summary>How large it is, and what sets it apart from others.</summary>
		[VertexLayout.TexCoord] public Vector2 TexCoord1;

		/// <summary>Which of the <see cref="Kind"/>s it is, how freely it sways, how far it drifts, and how much there is of it.</summary>
		[VertexLayout.Color] public Vector4 Data;
	}

	enum Kind { Strand, Veil, Wisp, Mote }

	/// <summary>The furthest the shader carries anything from its place, but for how large it is itself.</summary>
	const float Furthest = 14;

	/// <summary>How many corners there are across a veil.</summary>
	const int VeilAcross = 5;

	float largest;
	readonly List<Vertex> vertices = new();
	readonly List<int> indices = new();

	public BBox Bounds { get; private set; }
	public int Triangles => indices.Count / 3;
	public bool Empty => indices.Count == 0;

	/// <summary>A block of the map's worth of coral. What's fine is only seen from near by.</summary>
	internal sealed record Chunk( bool Fine, float Span, CoralMesh Mesh );

	/// <summary>Everything, split up by where it is and how large it is. Any thread.</summary>
	internal sealed class Parts( float smallest, float least )
	{
		readonly Dictionary<(int Size, bool Fine, int, int, int), CoralMesh> all = new();
		readonly Dictionary<(int, int, int), List<(Vector3 At, float Far)>> pins = new();

		/// <summary>How far around a pin it's held back at most.</summary>
		const float Hold = 100;

		CoralMesh At( Vector3 at, float span, bool fine )
		{
			int large = Math.Clamp( (int)MathF.Round( MathF.Log2( MathF.Max( span / smallest, 1 ) ) ), 0, 8 );
			float size = MathF.Max( SpanOf( large ) * 5, least );
			var key = (large, fine, (int)MathF.Floor( at.x / size ), (int)MathF.Floor( at.y / size ), (int)MathF.Floor( at.z / size ));
			if ( !all.TryGetValue( key, out var part ) )
				all[key] = part = new CoralMesh();
			return part;
		}

		float SpanOf( int large ) => smallest * MathF.Pow( 2, large );
		static (int, int, int) Cell( Vector3 at ) => ((int)MathF.Floor( at.x / Hold ), (int)MathF.Floor( at.y / Hold ), (int)MathF.Floor( at.z / Hold ));

		public void Add( in CoralStrand strand, float span ) => At( strand.Path[strand.Path.Length / 2], span, true ).Add( strand );
		public void Add( in CoralTube tube, float span, bool fine ) => At( tube.Path[tube.Path.Length / 2], span, fine ).Add( tube );
		public void Add( in CoralKnot knot, float apart ) => At( knot.Position, knot.Span, false ).AddWisp( knot.Position, knot.Radius * (knot.Large ? 7 : 4), apart );
		public void AddMote( Vector3 at, float radius, float drifts, float apart, float span ) => At( at, span, true ).AddMote( at, radius, drifts, apart );

		/// <summary>Has it stay where it is around a point, where it holds on to something that doesn't sway.</summary>
		public void Pin( Vector3 at, float far )
		{
			far = MathF.Min( far, Hold );
			var (x, y, z) = Cell( at );
			for ( int i = 0; i < 27; i++ )
			{
				var key = (x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1);
				if ( !pins.TryGetValue( key, out var list ) )
					pins[key] = list = new();
				list.Add( (at, far) );
			}
		}

		float Loose( Vector3 at )
		{
			float loose = 1;
			if ( pins.TryGetValue( Cell( at ), out var near ) )
			{
				foreach ( var pin in near )
					loose = MathF.Min( loose, CoralMesh.Loose( at.Distance( pin.At ), pin.Far ) );
			}
			return loose;
		}

		public List<Chunk> Finish()
		{
			var chunks = new List<Chunk>();
			foreach ( var (key, mesh) in all.OrderBy( x => x.Key ) )
			{
				if ( mesh.Empty )
					continue;
				mesh.Loosen( Loose );
				mesh.Measure();
				chunks.Add( new Chunk( key.Fine, SpanOf( key.Size ), mesh ) );
			}
			return chunks;
		}
	}

	/// <summary>How freely it sways this far from where it's held.</summary>
	public static float Loose( float away, float far )
	{
		float t = Math.Clamp( away / far, 0, 1 );
		return t * t * (3 - 2 * t);
	}

	/// <summary>Says for every place how freely it sways, from 0 to 1.</summary>
	public void Loosen( Func<Vector3, float> how )
	{
		for ( int i = 0; i < vertices.Count; i++ )
			vertices[i] = vertices[i] with { Data = vertices[i].Data with { y = how( vertices[i].Position ) } };
	}

	/// <summary>Works out how far it goes, with or without all that it sways.</summary>
	public void Measure( bool still = false )
	{
		if ( vertices.Count > 0 )
			Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ).Grow( still ? 0 : Furthest + largest );
	}

	/// <summary>Has it all as seen from a point.</summary>
	public void Move( Vector3 by )
	{
		for ( int i = 0; i < vertices.Count; i++ )
			vertices[i] = vertices[i] with { Position = vertices[i].Position + by };
		Bounds = Bounds.Translate( by );
	}

	/// <summary>A veil, with enough corners across for it to billow.</summary>
	public void Add( in CoralStrand strand )
	{
		int first = vertices.Count, count = strand.Path.Length;
		for ( int i = 0; i < count; i++ )
		{
			var ahead = (strand.Path[Math.Min( i + 1, count - 1 )] - strand.Path[Math.Max( i - 1, 0 )]).Normal;
			var normal = strand.Side[i].Cross( ahead ).Normal;
			largest = MathF.Max( largest, strand.Half[i] );
			for ( int s = 0; s < VeilAcross; s++ )
			{
				float across = s / (VeilAcross - 1f);
				vertices.Add( new Vertex
				{
					Position = strand.Path[i] + strand.Side[i] * strand.Half[i] * (across * 2 - 1),
					Normal = normal,
					Tangent = new Vector4( ahead, 1 ),
					TexCoord0 = new Vector2( strand.Along[i], across ),
					TexCoord1 = new Vector2( strand.Half[i], strand.Row ),
					Data = new Vector4( (float)Kind.Veil, 1, 0, 1 ),
				} );
				if ( i > 0 && s > 0 )
					Join( first + i * VeilAcross + s, VeilAcross );
			}
		}
	}

	/// <summary>A filament. It's as good as flat, and the shader turns it to whoever looks.</summary>
	public void Add( in CoralTube tube )
	{
		int first = vertices.Count;
		for ( int i = 0; i < tube.Path.Length; i++ )
		{
			largest = MathF.Max( largest, tube.Radius[i] * 3.5f );
			for ( int s = 0; s < 2; s++ )
			{
				vertices.Add( new Vertex
				{
					Position = tube.Path[i],
					Normal = tube.Ahead[i],
					Tangent = new Vector4( CoralPlan.Beside( Vector3.Zero, tube.Ahead[i] ), 1 ),
					TexCoord0 = new Vector2( tube.Along[i], s * 2 - 1 ),
					TexCoord1 = new Vector2( tube.Radius[i], tube.Row ),
					Data = new Vector4( (float)Kind.Strand, 1, 0, tube.There[i] ),
				} );
			}
			if ( i > 0 )
				Join( first + i * 2 + 1, 2 );
		}
	}

	/// <summary>Fills in between a corner, the one before it, and those a row back.</summary>
	void Join( int at, int row ) => indices.AddRange( new[] { at - row - 1, at - row, at - 1, at - 1, at - row, at } );

	/// <summary>A knot of light, where filaments meet.</summary>
	public void AddWisp( Vector3 center, float radius, float apart ) => AddPoint( Kind.Wisp, center, radius, 0, apart );

	/// <summary>A speck that drifts about.</summary>
	public void AddMote( Vector3 center, float radius, float drifts, float apart ) => AddPoint( Kind.Mote, center, radius, drifts, apart );

	void AddPoint( Kind kind, Vector3 center, float radius, float drifts, float apart )
	{
		int first = vertices.Count;
		largest = MathF.Max( largest, radius + drifts * 1.5f );
		for ( int i = 0; i < 4; i++ )
		{
			vertices.Add( new Vertex
			{
				Position = center,
				Normal = Vector3.Up,
				Tangent = new Vector4( Vector3.Forward, 1 ),
				TexCoord0 = new Vector2( i % 2 * 2 - 1, i / 2 * 2 - 1 ),
				TexCoord1 = new Vector2( radius, apart ),
				Data = new Vector4( (float)kind, 1, drifts, 1 ),
			} );
		}
		Join( first + 3, 2 );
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
