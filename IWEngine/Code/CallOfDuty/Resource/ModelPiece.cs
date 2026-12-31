using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>What one surface of a model looks like and where it is, ready to upload. Making it is safe on any thread.</summary>
sealed class ModelPiece : MeshPiece
{
	public string Look { get; private init; }
	/// <summary>Whether something else is there for its back.</summary>
	public bool OneSided { get; private init; }
	/// <summary>Which of a vehicle's tracks it is, or below zero.</summary>
	public int Track { get; private init; } = -1;

	/// <param name="map">New numbers for the bones, if it becomes part of a bigger model.</param>
	public static ModelPiece Of( string look, GameMesh mesh, bool skinned, int[] map = null )
	{
		var vertices = mesh.Vertices.Select( x => Vertex( x.Position.ToVector(), x.Normal.ToVector(), x.U, x.V ) ).ToArray();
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
			vertices[i] = Vertex( all[from].Position.ToVector() + move + normal * lift, normal, all[from].U, all[from].V );
			sheet[i] = new( all[from].LightU, all[from].LightV );
		}
		return new() { Look = look, Vertices = vertices, Indices = indices, Sheet = sheet, Bounds = BoundsOf( vertices ) };
	}

	static ModelVertex Vertex( Vector3 at, Vector3 normal, float u, float v ) => new()
	{
		Position = at,
		Normal = normal,
		TexCoord = new( u, v ),
		Color = new Color32( 255, 255, 255, 255 ),
		// Nothing in this game has bumps, so any direction along the surface will do
		Tangent = new Vector4( Vector3.Cross( normal, MathF.Abs( normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal, 1 )
	};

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

	/// <summary>Some of its triangles, maybe with other bones.</summary>
	public ModelPiece Part( int[] indices, VertexSkin[] skins, int track = -1 ) => new() { Look = Look, Vertices = Vertices, Skins = skins, Indices = indices, Bounds = Bounds, OneSided = OneSided, Track = track };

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

	public Mesh ToMesh( MaterialCache materials ) => ToMesh( materials.Get( Look, OneSided, Track ) );
}
