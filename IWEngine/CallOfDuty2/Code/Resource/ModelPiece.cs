using System.Runtime.InteropServices;
using CallOfDuty2.Formats;

namespace CallOfDuty2;

[StructLayout( LayoutKind.Sequential )]
struct ModelVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.Color] public Color32 Color;
}

/// <summary>The same vertex with its place in a picture of the light.</summary>
[StructLayout( LayoutKind.Sequential )]
struct LitVertex( ModelVertex vertex, Vector2 sheet )
{
	[VertexLayout.Position] public Vector3 Position = vertex.Position;
	[VertexLayout.Normal] public Vector3 Normal = vertex.Normal;
	[VertexLayout.Tangent] public Vector4 Tangent = vertex.Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = vertex.TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 Sheet = sheet;
	[VertexLayout.Color] public Color32 Color = vertex.Color;
}

/// <summary>The same vertex with the bones that move it.</summary>
[StructLayout( LayoutKind.Sequential )]
struct SkinnedVertex( ModelVertex vertex, VertexSkin skin )
{
	[VertexLayout.Position] public Vector3 Position = vertex.Position;
	[VertexLayout.Normal] public Vector3 Normal = vertex.Normal;
	[VertexLayout.Tangent] public Vector4 Tangent = vertex.Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = vertex.TexCoord;
	[VertexLayout.Color] public Color32 Color = vertex.Color;
	[VertexLayout.BlendIndices] public Color32 Bones = new( skin.Bone0, skin.Bone1, skin.Bone2, skin.Bone3 );
	[VertexLayout.BlendWeight] public Color32 Weights = new( skin.Weight0, skin.Weight1, skin.Weight2, skin.Weight3 );
}

/// <summary>What one surface of a model looks like and where it is, ready to upload. Making it is safe on any thread.</summary>
sealed class ModelPiece
{
	public string Look { get; private init; }
	public ModelVertex[] Vertices { get; private init; }
	/// <summary>Null when the model has no skeleton.</summary>
	public VertexSkin[] Skins { get; private init; }
	/// <summary>Where each vertex is in a picture of the light. Only parts of a level have one.</summary>
	public Vector2[] Sheet { get; private init; }
	public int[] Indices { get; private init; }
	public BBox Bounds { get; private init; }
	/// <summary>Whether something else is there for its back.</summary>
	public bool OneSided { get; private init; }

	/// <param name="map">New numbers for the bones, if it becomes part of a bigger model.</param>
	public static ModelPiece Of( string look, GameMesh mesh, bool skinned, int[] map = null )
	{
		var vertices = mesh.Vertices.Select( x => Vertex( x.Position.ToVector(), x.Normal.ToVector(), x.Along.ToVector(), x.Mirrored, x.U, x.V ) ).ToArray();
		byte bone( byte own, byte weight ) => map is null || weight == 0 ? own : (byte)map[own];
		return new()
		{
			Look = look,
			Vertices = vertices,
			Indices = mesh.Indices,
			Bounds = BoundsOf( vertices ),
			Skins = !skinned ? null : mesh.Vertices.Select( x => x.Skin with
			{
				Bone0 = bone( x.Skin.Bone0, 1 ),
				Bone1 = bone( x.Skin.Bone1, x.Skin.Weight1 ),
				Bone2 = bone( x.Skin.Bone2, x.Skin.Weight2 ),
				Bone3 = bone( x.Skin.Bone3, x.Skin.Weight3 )
			} ).ToArray()
		};
	}

	/// <summary>Parts of a level that look the same, moved together.</summary>
	/// <param name="lift">How far to move it away from what it lies on.</param>
	/// <returns>Null when there's nothing to see.</returns>
	public static ModelPiece Of( string look, WorldVertex[] all, IReadOnlyList<int> triangles, Vector3 move, float lift )
	{
		var places = new Dictionary<int, int>();
		var indices = new int[triangles.Count];
		for ( int i = 0; i < indices.Length; i++ )
		{
			if ( !places.TryGetValue( triangles[i], out int place ) ) places[triangles[i]] = place = places.Count;
			indices[i] = place;
		}
		if ( indices.Length == 0 ) return null;
		var vertices = new ModelVertex[places.Count];
		var sheet = new Vector2[places.Count];
		foreach ( var (from, i) in places )
		{
			var normal = all[from].Normal.ToVector();
			vertices[i] = Vertex( all[from].Position.ToVector() + move + normal * lift, normal, all[from].Along.ToVector(), all[from].Mirrored, all[from].U, all[from].V );
			sheet[i] = new( all[from].LightU, all[from].LightV );
		}
		return new() { Look = look, Vertices = vertices, Indices = indices, Sheet = sheet, Bounds = BoundsOf( vertices ) };
	}

	static ModelVertex Vertex( Vector3 at, Vector3 normal, Vector3 along, bool mirrored, float u, float v ) => new()
	{
		Position = at,
		Normal = normal,
		TexCoord = new( u, v ),
		Color = new Color32( 255, 255, 255, 255 ),
		Tangent = new Vector4( along, mirrored ? -1 : 1 )
	};

	static BBox BoundsOf( ModelVertex[] vertices )
	{
		var bounds = new BBox( vertices[0].Position, vertices[0].Position );
		foreach ( var vertex in vertices ) bounds = bounds.AddPoint( vertex.Position );
		return bounds;
	}

	/// <summary>Many small things that look the same as a single one, seen from somewhere.</summary>
	public static ModelPiece Join( IEnumerable<(ModelPiece Piece, Transform At)> all, Vector3 from )
	{
		var (vertices, indices, look, oneSided) = (new List<ModelVertex>(), new List<int>(), "", false);
		foreach ( var (piece, at) in all )
		{
			int first = vertices.Count;
			(look, oneSided) = (piece.Look, piece.OneSided);
			foreach ( var vertex in piece.Vertices )
				vertices.Add( vertex with { Position = at.PointToWorld( vertex.Position ) - from, Normal = at.Rotation * vertex.Normal, Tangent = new Vector4( at.Rotation * (Vector3)vertex.Tangent, vertex.Tangent.w ) } );
			foreach ( int index in piece.Indices ) indices.Add( first + index );
		}
		var own = vertices.ToArray();
		return new() { Look = look, OneSided = oneSided, Vertices = own, Indices = indices.ToArray(), Bounds = BoundsOf( own ) };
	}

	/// <summary>The same without bones, for what never moves.</summary>
	public ModelPiece Still() => new() { Look = Look, Vertices = Vertices, Indices = Indices, Bounds = Bounds, OneSided = OneSided };

	/// <summary>
	/// The game's leaves often are there twice, in the same place: once for each side, with light of their own. Drawn from both sides,
	/// they would take turns at random. So these are only seen from their own side, and the rest from both.
	/// </summary>
	/// <param name="pieces">All of a model, as the other side can be in another piece.</param>
	public static ModelPiece[] SplitSides( ModelPiece[] pieces, Func<string, bool> twoSided )
	{
		var sides = new Dictionary<Triangle, int>();
		foreach ( var piece in pieces )
			if ( twoSided( piece.Look ) )
				for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
				{
					var (key, turned) = piece.TriangleAt( i );
					sides[key] = sides.GetValueOrDefault( key ) | (turned ? 2 : 1);
				}
		var (all, drawn) = (new List<ModelPiece>(), new HashSet<(Triangle, bool)>());
		foreach ( var piece in pieces )
		{
			if ( !twoSided( piece.Look ) )
			{
				all.Add( piece );
				continue;
			}
			var (own, both) = (new List<int>(), new List<int>());
			for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
			{
				var (key, turned) = piece.TriangleAt( i );
				if ( drawn.Add( (key, turned) ) ) (sides[key] == 3 ? own : both).AddRange( piece.Indices.AsSpan( i, 3 ).ToArray() );
			}
			if ( own.Count > 0 ) all.Add( piece.With( [.. own], true ) );
			if ( both.Count > 0 ) all.Add( piece.With( [.. both], false ) );
		}
		return [.. all];
	}

	ModelPiece With( int[] indices, bool oneSided ) => new() { Look = Look, Vertices = Vertices, Skins = Skins, Sheet = Sheet, Indices = indices, Bounds = Bounds, OneSided = oneSided };

	/// <summary>A triangle by where its corners are, in any order.</summary>
	readonly record struct Triangle( (int, int, int) A, (int, int, int) B, (int, int, int) C );

	/// <summary>One of the triangles, and whether its corners go the other way around.</summary>
	(Triangle, bool) TriangleAt( int first )
	{
		static (int, int, int) spot( Vector3 at ) => ((int)MathF.Round( at.x * 8 ), (int)MathF.Round( at.y * 8 ), (int)MathF.Round( at.z * 8 ));
		var (a, b, c, turned) = (spot( Vertices[Indices[first]].Position ), spot( Vertices[Indices[first + 1]].Position ), spot( Vertices[Indices[first + 2]].Position ), false);
		if ( a.CompareTo( b ) > 0 ) (a, b, turned) = (b, a, !turned);
		if ( b.CompareTo( c ) > 0 ) (b, c, turned) = (c, b, !turned);
		if ( a.CompareTo( b ) > 0 ) (a, b, turned) = (b, a, !turned);
		return (new( a, b, c ), turned);
	}

	public Mesh ToMesh( MaterialCache materials ) => ToMesh( materials.Get( Look, OneSided ) );

	public Mesh ToMesh( Material material )
	{
		var mesh = new Mesh( material );
		if ( Skins is not null )
		{
			var bound = new SkinnedVertex[Vertices.Length];
			for ( int i = 0; i < bound.Length; i++ ) bound[i] = new( Vertices[i], Skins[i] );
			mesh.CreateVertexBuffer<SkinnedVertex>( bound.Length, bound.AsSpan() );
		}
		else if ( Sheet is not null )
		{
			var lit = new LitVertex[Vertices.Length];
			for ( int i = 0; i < lit.Length; i++ ) lit[i] = new( Vertices[i], Sheet[i] );
			mesh.CreateVertexBuffer<LitVertex>( lit.Length, lit.AsSpan() );
		}
		else mesh.CreateVertexBuffer<ModelVertex>( Vertices.Length, Vertices.AsSpan() );
		mesh.CreateIndexBuffer( Indices.Length, Indices.AsSpan() );
		mesh.Bounds = Bounds;
		return mesh;
	}
}
