using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>Converts one catalog object's default-swatch meshes to a Sandbox Model.
/// Vertex layout, builder sequence, and material-group registration mirror the Quake
/// mount's AliasModel loader (proven in-world). Materials are derived children
/// ("m{mesh}_{slot}.vmat", slot 0 = default variant) resolved lazily via ResolveChild.
/// Mesh validation (index range, NaN/Infinity guard) and the combined collision mesh +
/// simplified physics hull follow the Sims4Mount fork by TheDimin (@TheDimin,
/// https://github.com/TheDimin/sbox-public/tree/Sims4Mount/engine/Mounting/Sandbox.Mounting.Sims4).</summary>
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
		var collisionPositions = new List<Vector3>();
		var collisionIndices = new List<int>();

		for ( int i = 0; i < meshes.Count; i++ )
		{
			foreach ( var converted in Geometry.ConvertMeshes( new List<DecodedMesh> { meshes[i] } ) )
			{
				var material = ResolveMaterial( i );
				int vertexCount = converted.Positions.Length;
				int[] indices = new int[converted.Indices.Length];
				for ( int k = 0; k < indices.Length; k++ ) indices[k] = converted.Indices[k];

				// Out-of-range indices cause GPU DMA faults; NaN/Infinity positions can hang the driver.
				bool badIndices = false;
				for ( int k = 0; k < indices.Length; k++ )
					if ( (uint)indices[k] >= (uint)vertexCount ) { badIndices = true; break; }
				if ( badIndices )
				{
					loadWarnings.Add( $"mesh {i}: out-of-range index in {indices.Length} indices / {vertexCount} vertices" );
					continue;
				}

				var vertices = new Vertex[vertexCount];
				bool badVertex = false;
				for ( int v = 0; v < vertexCount; v++ )
				{
					var p = ToSandbox( converted.Positions[v] );
					if ( !float.IsFinite( p.x ) || !float.IsFinite( p.y ) || !float.IsFinite( p.z ) ) { badVertex = true; break; }
					vertices[v] = new Vertex
					{
						Position = p,
						Normal = ToSandbox( converted.Normals[v] ),
						Uv = new Vector2( converted.Uv1[v].X, converted.Uv1[v].Y ),
						Bones = new Color32( 0, 0, 0, 0 ),
						Weights = new Color32( 255, 0, 0, 0 ),
					};
				}
				if ( badVertex )
				{
					loadWarnings.Add( $"mesh {i}: NaN/Infinity in vertex positions" );
					continue;
				}

				groupMaterials.Add( material );
				var mesh = new Mesh( material );
				mesh.CreateVertexBuffer<Vertex>( vertices.Length, vertices );
				mesh.CreateIndexBuffer( indices.Length, indices );
				var b = ToSandbox( converted.Bounds );
				mesh.Bounds = b;

				builder.AddMesh( mesh );
				union = haveBounds ? Union( union, b ) : b;
				haveBounds = true;
				if ( traceBind == null )
				{
					traceBind = converted.Positions.Select( ToSandbox ).ToArray();
					traceIndices = indices;
				}

				int baseIndex = collisionPositions.Count;
				for ( int v = 0; v < vertices.Length; v++ ) collisionPositions.Add( vertices[v].Position );
				for ( int k = 0; k < indices.Length; k++ ) collisionIndices.Add( indices[k] + baseIndex );
				meshCount++;
			}
		}

		if ( meshCount == 0 || traceBind == null )
			throw new InvalidDataException( Path + ": no convertible meshes for '" + catalogObject.Name + "' (" + string.Join( "; ", loadWarnings ) + ")" );

		// Combined collision + trace geometry from all meshes.
		builder.AddCollisionMesh( collisionPositions.ToArray(), collisionIndices.ToArray() );
		builder.AddTraceMesh( traceBind, traceIndices );

		// Simplified convex hull so props have a solid physics body alongside the trace mesh.
		try
		{
			builder.AddBody().AddHull( collisionPositions.ToArray(), Transform.Zero, new PhysicsBodyBuilder.HullSimplify
			{
				AngleTolerance = 0.1f,
				DistanceTolerance = 0.1f,
				Method = PhysicsBodyBuilder.SimplifyMethod.QEM,
			} );
		}
		catch ( Exception ex )
		{
			loadWarnings.Add( "physics hull: " + ex.Message );
		}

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
