using System.Runtime.InteropServices;
using BlackOps2.Formats;

namespace BlackOps2;

[StructLayout( LayoutKind.Sequential )]
struct ModelVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.Color] public Color32 Color;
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
sealed class ModelPiece
{
	const int VertexSize = 32;

	public ZoneMaterial Material { get; private init; }
	public ModelVertex[] Vertices { get; private init; }
	/// <summary>Null when the model has no skeleton.</summary>
	public VertexSkin[] Skins { get; private init; }
	public int[] Indices { get; private init; }
	public BBox Bounds { get; private init; }

	public static ModelPiece[] Read( Zone zone, ZoneModel model ) =>
		model.Surfaces.Where( x => x.TriangleCount > 0 && x.VertexCount > 0 ).Select( x => Read( zone, x, model.Bones.Length ) ).ToArray();

	static ModelPiece Read( Zone zone, ZoneSurface surface, int bones )
	{
		var vertices = new ModelVertex[surface.VertexCount];
		for ( int i = 0; i < vertices.Length; i++ ) vertices[i] = ReadVertex( zone.Bytes( surface.Vertices.At( i * VertexSize ), VertexSize ) );

		// The game's front faces wind the other way
		var indices = new int[surface.TriangleCount * 3];
		for ( int i = 0; i < indices.Length; i += 3 )
		{
			indices[i] = zone.U16( surface.Triangles.At( i * 2 ) );
			indices[i + 1] = zone.U16( surface.Triangles.At( i * 2 + 4 ) );
			indices[i + 2] = zone.U16( surface.Triangles.At( i * 2 + 2 ) );
		}
		return new()
		{
			Material = surface.Material, Vertices = vertices, Indices = indices, Bounds = BoundsOf( vertices ),
			Skins = bones > 1 ? SkinReader.Read( zone, surface, bones ) : null
		};
	}

	static BBox BoundsOf( ModelVertex[] vertices )
	{
		var bounds = new BBox( vertices[0].Position, vertices[0].Position );
		foreach ( var vertex in vertices ) bounds = bounds.AddPoint( vertex.Position );
		return bounds;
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
				Bone0 = Bone( skin.Bone0 ), Bone1 = skin.Weight1 > 0 ? Bone( skin.Bone1 ) : (byte)0,
				Bone2 = skin.Weight2 > 0 ? Bone( skin.Bone2 ) : (byte)0, Bone3 = skin.Weight3 > 0 ? Bone( skin.Bone3 ) : (byte)0
			};
		}
		var indices = new List<int>( Indices.Length );
		for ( int i = 0; i < Indices.Length; i += 3 )
			if ( !hidden[Skins?[Indices[i]].Bone0 ?? 0] ) indices.AddRange( [Indices[i], Indices[i + 1], Indices[i + 2]] );
		if ( indices.Count == 0 ) return null;

		var vertices = Vertices.Select( x => x with
		{
			Position = place.PointToWorld( x.Position ), Normal = place.NormalToWorld( x.Normal ),
			Tangent = new Vector4( place.NormalToWorld( new Vector3( x.Tangent.x, x.Tangent.y, x.Tangent.z ) ), x.Tangent.w )
		} ).ToArray();
		return new() { Material = Material, Vertices = vertices, Skins = skins, Indices = indices.ToArray(), Bounds = BoundsOf( vertices ) };
	}

	/// <param name="finish">What to put on it, if it's part of an upgraded gun.</param>
	public Mesh ToMesh( MaterialCache materials, GunFinish finish = null ) => ToMesh( materials.Get( Material, finish?.For( Material ) ) );

	/// <summary>The same shape again for each layer of light on its finish.</summary>
	public IEnumerable<Mesh> ToGlow( MaterialCache materials, GunFinish finish ) =>
		finish?.For( Material ) is { } look ? materials.GetGlow( look ).Select( ToMesh ) : [];

	Mesh ToMesh( Material material )
	{
		var mesh = new Mesh( material );
		if ( Skins is not null )
		{
			var bound = new SkinnedVertex[Vertices.Length];
			for ( int i = 0; i < bound.Length; i++ ) bound[i] = new( Vertices[i], Skins[i] );
			mesh.CreateVertexBuffer<SkinnedVertex>( bound.Length, bound.AsSpan() );
		}
		else mesh.CreateVertexBuffer<ModelVertex>( Vertices.Length, Vertices.AsSpan() );
		mesh.CreateIndexBuffer( Indices.Length, Indices.AsSpan() );
		mesh.Bounds = Bounds;
		return mesh;
	}

	static ModelVertex ReadVertex( ReadOnlySpan<byte> v )
	{
		var tangent = Unpack( BitConverter.ToUInt32( v[28..] ) );
		return new()
		{
			Position = new Vector3( BitConverter.ToSingle( v ), BitConverter.ToSingle( v[4..] ), BitConverter.ToSingle( v[8..] ) ),
			Normal = Unpack( BitConverter.ToUInt32( v[24..] ) ),
			Tangent = new Vector4( tangent, BitConverter.ToSingle( v[12..] ) < 0 ? -1 : 1 ),
			TexCoord = new Vector2( (float)BitConverter.ToHalf( v[20..] ), (float)BitConverter.ToHalf( v[22..] ) ),
			Color = new Color32( 255, 255, 255, 255 )
		};
	}

	/// <summary>Three signed ten bit numbers.</summary>
	static Vector3 Unpack( uint packed ) =>
		new Vector3( (int)(packed << 22) >> 22, (int)(packed << 12) >> 22, (int)(packed << 2) >> 22 ).Normal;
}
