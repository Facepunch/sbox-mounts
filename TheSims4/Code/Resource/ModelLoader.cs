using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Converts one catalog object's default-swatch meshes to a Sandbox Model.
/// Vertex layout, builder sequence, and material-group registration mirror the Quake
/// mount's AliasModel loader (proven in-world). Materials are derived children
/// ("m{mesh}_{slot}.vmat", slot 0 = default variant) resolved lazily via ResolveChild.</summary>
public sealed class ModelLoader( CatalogObject catalogObject ) : ResourceLoader<TheSims4Mount>
{
	// Same layout Quake mount meshes use successfully in-world.
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector2 Uv;
		[VertexLayout.BlendIndices] public Color32 Bones;
		[VertexLayout.BlendWeight] public Color32 Weights;
	}

	readonly object gate = new();
	List<List<ResolvedMaterial>> materialsByMesh;
	readonly List<string> loadWarnings = new();

	List<List<ResolvedMaterial>> MaterialsByMesh()
	{
		lock ( gate )
		{
			return materialsByMesh ??= SimsCatalog.ResolveMaterialsByMesh(
				Host.Packages, catalogObject, Host.Catalog.Strings, msg => loadWarnings.Add( msg ) );
		}
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = default;
		if ( !name.StartsWith( "m", StringComparison.Ordinal ) || !name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) )
			return null;
		var parts = name[1..^5].Split( '_' );
		if ( parts.Length != 2 || !int.TryParse( parts[0], out int meshIndex ) || !int.TryParse( parts[1], out int slot ) )
			return null;
		var byMesh = MaterialsByMesh();
		if ( meshIndex < 0 || meshIndex >= byMesh.Count ) return null;
		if ( slot < 0 || slot >= byMesh[meshIndex].Count ) return null;
		type = ResourceType.Material;
		return new MaterialLoader( byMesh[meshIndex][slot] );
	}

	protected override object Load()
	{
		var meshes = SimsCatalog.LoadDecodedMeshes( Host.Packages, catalogObject.ModelBlocks,
			msg => loadWarnings.Add( msg ) );
		if ( meshes.Count == 0 )
			throw new InvalidDataException( Path + ": no decodable meshes for '" + catalogObject.Name + "' (" + string.Join( "; ", loadWarnings ) + ")" );

		var builder = Model.Builder.WithName( Path );
		BBox union = default;
		bool haveBounds = false;
		Vector3[] traceBind = null;
		int[] traceIndices = null;
		int meshCount = 0;
		var groupMaterials = new List<Material>();

		for ( int i = 0; i < meshes.Count; i++ )
		{
			foreach ( var converted in Geometry.ConvertMeshes( new List<DecodedMesh> { meshes[i] } ) )
			{
				var material = ResolveMaterial( i );
				groupMaterials.Add( material );
				var mesh = new Mesh( material );
				var vertices = new Vertex[converted.Positions.Length];
				for ( int v = 0; v < vertices.Length; v++ )
				{
					vertices[v] = new Vertex
					{
						Position = ToSandbox( converted.Positions[v] ),
						Normal = ToSandbox( converted.Normals[v] ),
						Uv = new Vector2( converted.Uv1[v].X, converted.Uv1[v].Y ),
						Bones = new Color32( 0, 0, 0, 0 ),
						Weights = new Color32( 255, 0, 0, 0 ),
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
			throw new InvalidDataException( Path + ": no convertible meshes for '" + catalogObject.Name + "' (" + string.Join( "; ", loadWarnings ) + ")" );

		builder.AddTraceMesh( traceBind, traceIndices );
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, union );
		builder.AddMaterialGroup( "Skin 0" ).AddMaterials( groupMaterials.Distinct().ToArray() );
		builder.WithViewBounds( union );
		builder.WithHullBounds( union );
		return builder.Create();
	}

	Material ResolveMaterial( int meshIndex )
	{
		var material = Material.Load( $"{Path}/m{meshIndex}_0.vmat" );
		if ( material is { IsError: false } )
			return material;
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
