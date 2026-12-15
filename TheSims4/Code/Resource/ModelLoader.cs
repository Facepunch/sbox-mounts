using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Converts one catalog object's default-swatch meshes to a Sandbox Model:
/// MODL -> best LOD -> MLOD -> Geometry.ConvertMeshes (state slices, Rx90 + metre-to-inch,
/// degenerate faces dropped) -> Mesh per converted mesh with its default-variant material.</summary>
public sealed class ModelLoader( CatalogObject catalogObject ) : ResourceLoader<TheSims4Mount>
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.Color] public Color32 Color;
	}

	protected override object Load()
	{
		var loadWarnings = new List<string>();
		var meshes = SimsCatalog.LoadDecodedMeshes( Host.Packages, catalogObject.ModelBlocks, msg => loadWarnings.Add( msg ) );
		if ( meshes.Count == 0 )
		{
			throw new InvalidDataException( Path + ": no decodable meshes for '" + catalogObject.Name + "' (" + string.Join( "; ", loadWarnings ) + ")" );
		}

		var builder = Model.Builder.WithName( Path );
		BBox union = default;
		bool haveBounds = false;
		Vector3[] traceBind = null;
		int[] traceIndices = null;
		int meshCount = 0;

		for ( int i = 0; i < meshes.Count; i++ )
		{
			foreach ( var converted in Geometry.ConvertMeshes( new List<DecodedMesh> { meshes[i] } ) )
			{
				var material = ResolveMaterial( i, converted );
				var mesh = new Mesh( material );
				var vertices = new Vertex[converted.Positions.Length];
				for ( int v = 0; v < vertices.Length; v++ )
				{
					Color32 color = new( 255, 255, 255, 255 );
					if ( converted.Colors.Length == converted.Positions.Length * 4 )
					{
						int o = v * 4;
						color = new Color32( converted.Colors[o], converted.Colors[o + 1], converted.Colors[o + 2], converted.Colors[o + 3] );
					}
					vertices[v] = new Vertex
					{
						Position = ToSandbox( converted.Positions[v] ),
						Normal = ToSandbox( converted.Normals[v] ),
						Uv = new Vector2( converted.Uv1[v].X, converted.Uv1[v].Y ),
						Tangent = new Vector4( converted.Tangents[v].X, converted.Tangents[v].Y, converted.Tangents[v].Z, converted.Tangents[v].W ),
						Color = color,
					};
				}
				mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
				mesh.CreateIndexBuffer( converted.Indices.Length, converted.Indices );
				var b = ToSandbox( converted.Bounds );
				mesh.Bounds = b;

				builder.AddMesh( mesh );
				union = haveBounds ? Union( union, b ) : b;
				haveBounds = true;
				if ( traceBind == null )
				{
					traceBind = converted.Positions.Select( ToSandbox ).ToArray();
					traceIndices = converted.Indices;
				}
				meshCount++;
			}
		}

		if ( meshCount == 0 || traceBind == null )
		{
			throw new InvalidDataException( Path + ": no convertible meshes for '" + catalogObject.Name + "' (" + string.Join( "; ", loadWarnings ) + ")" );
		}

		builder.AddTraceMesh( traceBind, traceIndices );
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, union );
		return builder.Create();
	}

	Material ResolveMaterial( int meshIndex, ConvertedMesh converted )
	{
		var resolved = catalogObject.DefaultMaterials.FirstOrDefault( m => m.MeshIndex == meshIndex );
		if ( resolved != null )
		{
			var key = TheSims4Mount.MaterialKeyFor( resolved );
			var material = Material.Load( TheSims4Mount.MaterialMountPath( key ) );
			if ( material is { IsError: false } )
				return material;
		}
		return Material.Create( $"{Path}/{meshIndex}.vmat", "simple_color" );
	}

	static Vector3 ToSandbox( SimVector3 v ) => new( v.X, v.Y, v.Z );
	static BBox ToSandbox( SimBounds b ) => new() { Mins = ToSandbox( b.Min), Maxs = ToSandbox( b.Max ) };
	static BBox Union( BBox a, BBox b ) => new()
	{
		Mins = new Vector3( MathF.Min( a.Mins.x, b.Mins.x ), MathF.Min( a.Mins.y, b.Mins.y ), MathF.Min( a.Mins.z, b.Mins.z ) ),
		Maxs = new Vector3( MathF.Max( a.Maxs.x, b.Maxs.x ), MathF.Max( a.Maxs.y, b.Maxs.y ), MathF.Max( a.Maxs.z, b.Maxs.z ) ),
	};
}
