using System.Runtime.InteropServices;
using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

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

/// <summary>One material's share of a model, unpacked and ready to upload. Reading it is safe on any thread.</summary>
sealed partial class ModelPiece
{
	const int VertexSize = 32;

	public ZoneMaterial Material { get; private init; }
	public ModelVertex[] Vertices { get; private init; }
	/// <summary>Null when the model has no skeleton.</summary>
	public VertexSkin[] Skins { get; private init; }
	/// <summary>Where each vertex is in a picture of the light. Only parts of a level have one.</summary>
	public Vector2[] Sheet { get; private init; }
	public int[] Indices { get; private init; }
	public BBox Bounds { get; private init; }

	public static ModelPiece[] Read( Zone zone, ZoneModel model ) =>
		model.Surfaces.Where( x => x.TriangleCount > 0 && x.VertexCount > 0 && (x.Material is null || !MaterialCache.IsShade( x.Material )) ).Select( x => Read( zone, x, model.Bones.Length ) ).ToArray();

	/// <summary>The parts of a sky, whose clouds fade out towards their edges.</summary>
	public static ModelPiece[] ReadSky( Zone zone, ZoneModel model ) => model.Surfaces.Where( x => x.TriangleCount > 0 && x.VertexCount > 0 ).Select( x =>
	{
		var piece = Read( zone, x, 1 );
		for ( int i = 0; i < piece.Vertices.Length; i++ ) piece.Vertices[i].Color = new Color32( 255, 255, 255, zone.U8( x.Vertices.At( i * VertexSize + 19 ) ) );
		return piece;
	} ).ToArray();

	static ModelPiece Read( Zone zone, ZoneSurface surface, int bones )
	{
		var vertices = new ModelVertex[surface.VertexCount];
		for ( int i = 0; i < vertices.Length; i++ ) vertices[i] = ReadVertex( zone.Bytes( surface.Vertices.At( i * VertexSize ), VertexSize ) );
		// The dot of a sight is in the second picture from the right, and the ones next to it must not be seen
		if ( MaterialCache.IsRedDot( surface.Material ) )
			for ( int i = 0; i < vertices.Length; i++ ) vertices[i].TexCoord = (vertices[i].TexCoord + new Vector2( 2, 1 )) / MaterialCache.DotRoom;

		var indices = ReadTriangles( zone, surface.Triangles, surface.TriangleCount );
		return new()
		{
			Material = surface.Material,
			Vertices = vertices,
			Indices = indices,
			Bounds = BoundsOf( vertices ),
			Skins = bones > 1 ? SkinReader.Read( zone, surface, bones ) : null
		};
	}

	/// <summary>The game's front faces wind the other way.</summary>
	static int[] ReadTriangles( Zone zone, ZonePtr at, int count )
	{
		var indices = new int[count * 3];
		for ( int i = 0; i < indices.Length; i += 3 )
		{
			indices[i] = zone.U16( at.At( i * 2 ) );
			indices[i + 1] = zone.U16( at.At( i * 2 + 4 ) );
			indices[i + 2] = zone.U16( at.At( i * 2 + 2 ) );
		}
		return indices;
	}

	/// <summary>A part of the level itself.</summary>
	/// <param name="lift">How far to move it away from the wall behind it, if it's a decal.</param>
	/// <returns>Null when there's nothing to see.</returns>
	public static ModelPiece Read( Zone zone, ZoneWorldSurface surface, float lift )
	{
		var indices = ReadTriangles( zone, surface.Triangles, surface.TriangleCount );
		if ( indices.Length == 0 ) return null;
		// Several surfaces can share a long list of vertices, of which each needs only a few
		var places = new Dictionary<int, int>();
		for ( int i = 0; i < indices.Length; i++ )
		{
			if ( !places.TryGetValue( indices[i], out int place ) ) places[indices[i]] = place = places.Count;
			indices[i] = place;
		}
		var vertices = new ModelVertex[places.Count];
		var sheet = new Vector2[places.Count];
		foreach ( var (from, i) in places )
		{
			var data = zone.Bytes( surface.Vertices.At( from * ZoneWorld.VertexSize ), ZoneWorld.VertexSize );
			var vertex = ReadVertex( data, true );
			sheet[i] = new Vector2( BitConverter.ToSingle( data[28..] ), BitConverter.ToSingle( data[32..] ) );
			// How much of a decal is left is up to its vertices, and so is how strong a light is
			float seen = data[19] / 255f * (MaterialCache.Adds( surface.Material ) ? MapLight.Linear( Math.Max( data[16], Math.Max( data[17], data[18] ) ) / 255f ) : 1);
			vertices[i] = vertex with { Position = vertex.Position + vertex.Normal * lift, Color = lift > 0 ? new Color32( 255, 255, 255, (byte)(seen * 255) ) : vertex.Color };
		}
		return new() { Material = surface.Material, Vertices = vertices, Sheet = sheet, Indices = indices, Bounds = BoundsOf( vertices ) };
	}

	/// <summary>Several pieces as one, moved by the same distance.</summary>
	public static ModelPiece Join( ZoneMaterial material, int strip, IEnumerable<ModelPiece> pieces, Vector3 move )
	{
		var vertices = new List<ModelVertex>();
		var indices = new List<int>();
		var sheet = new List<Vector2>();
		foreach ( var piece in pieces )
		{
			sheet.AddRange( piece.Sheet );
			int first = vertices.Count;
			vertices.AddRange( piece.Vertices.Select( x => x with { Position = x.Position + move } ) );
			indices.AddRange( piece.Indices.Select( x => first + x ) );
		}
		var all = vertices.ToArray();
		return new() { Material = material, Strip = strip, Vertices = all, Sheet = sheet.ToArray(), Indices = indices.ToArray(), Bounds = BoundsOf( all ) };
	}

	/// <summary>The same piece without bones, for what never moves. Leaves and grass get their light from above, whichever way they face.</summary>
	public ModelPiece Still()
	{
		bool leaves = MaterialCache.IsLeaves( Material );
		return Skins is null && !leaves ? this : new() { Material = Material, Vertices = leaves ? Vertices.Select( x => x with { Normal = Vector3.Up } ).ToArray() : Vertices, Indices = Indices, Bounds = Bounds };
	}

	/// <summary>The piece as part of a bigger model: moved into place, with its bones renumbered and some of them hidden.</summary>
	/// <returns>Null when nothing is left of it.</returns>
	public ModelPiece Fit( Transform place, int[] bones, bool[] hidden )
	{
		byte Bone( byte own ) => (byte)bones[own];
		var skins = new VertexSkin[Vertices.Length];
		for ( int i = 0; i < skins.Length; i++ )
		{
			// Single bone models carry no weights
			var skin = Skins?[i] ?? new VertexSkin { Weight0 = 255 };
			skins[i] = skin with
			{
				Bone0 = Bone( skin.Bone0 ),
				Bone1 = skin.Weight1 > 0 ? Bone( skin.Bone1 ) : (byte)0,
				Bone2 = skin.Weight2 > 0 ? Bone( skin.Bone2 ) : (byte)0,
				Bone3 = skin.Weight3 > 0 ? Bone( skin.Bone3 ) : (byte)0
			};
		}
		var indices = new List<int>( Indices.Length );
		for ( int i = 0; i < Indices.Length; i += 3 )
			if ( !hidden[Skins?[Indices[i]].Bone0 ?? 0] ) indices.AddRange( [Indices[i], Indices[i + 1], Indices[i + 2]] );
		if ( indices.Count == 0 ) return null;

		var vertices = Vertices.Select( x => x with
		{
			Position = place.PointToWorld( x.Position ),
			Normal = place.NormalToWorld( x.Normal ),
			Tangent = new Vector4( place.NormalToWorld( new Vector3( x.Tangent.x, x.Tangent.y, x.Tangent.z ) ), x.Tangent.w )
		} ).ToArray();
		return new() { Material = Material, Vertices = vertices, Skins = skins, Indices = indices.ToArray(), Bounds = BoundsOf( vertices ) };
	}

	/// <summary>The bone that its first corner is on. The game shows and hides a piece as a whole.</summary>
	public int FirstBone => Skins?[Indices[0]].Bone0 ?? 0;

	/// <summary>Something too small to see, with the same material and bones.</summary>
	public ModelPiece Speck() => new() { Material = Material, Vertices = [Vertices[0], Vertices[0], Vertices[0]], Skins = Skins is null ? null : [Skins[0], Skins[0], Skins[0]], Indices = [0, 1, 2], Bounds = new BBox( Vertices[0].Position, Vertices[0].Position ) };

	static BBox BoundsOf( ModelVertex[] vertices )
	{
		var bounds = new BBox( vertices[0].Position, vertices[0].Position );
		foreach ( var vertex in vertices ) bounds = bounds.AddPoint( vertex.Position );
		return bounds;
	}

	public Mesh ToMesh( MaterialCache materials ) => ToMesh( materials.Get( Material, CoverOf( Strip ) ) );

	/// <summary>A part of a level with the light that was painted for it.</summary>
	public Mesh ToMesh( MaterialCache materials, MapLight light, int sheet ) => ToMesh( light.For( materials, Material, sheet, CoverOf( Strip ) ) );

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

	/// <param name="level">The level itself keeps places on its textures as full numbers, as they repeat over long distances.</param>
	static ModelVertex ReadVertex( ReadOnlySpan<byte> v, bool level = false )
	{
		int facing = level ? 36 : 24;
		return new()
		{
			Position = new Vector3( BitConverter.ToSingle( v ), BitConverter.ToSingle( v[4..] ), BitConverter.ToSingle( v[8..] ) ),
			Normal = Unpack( v[facing..] ),
			Tangent = new Vector4( Unpack( v[(facing + 4)..] ), BitConverter.ToSingle( v[12..] ) < 0 ? -1 : 1 ),
			// Models have the second number first
			TexCoord = level ? new Vector2( BitConverter.ToSingle( v[20..] ), BitConverter.ToSingle( v[24..] ) ) : new Vector2( (float)BitConverter.ToHalf( v[22..] ), (float)BitConverter.ToHalf( v[20..] ) ),
			Color = new Color32( 255, 255, 255, 255 )
		};
	}

	/// <summary>Three bytes around a middle of 127. The fourth is their scale, which doesn't matter for a direction.</summary>
	static Vector3 Unpack( ReadOnlySpan<byte> v ) => new Vector3( v[0] - 127, v[1] - 127, v[2] - 127 ).Normal;
}
