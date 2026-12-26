using System.Numerics;

namespace Unity;

/// <summary>Turns a Unity Terrain component into s&amp;box meshes, splat material and collision.</summary>
internal static class TerrainBuilder
{
	/// <summary>Cells per mesh chunk. Keeps each batched aggregate within 16-bit index limits.</summary>
	const int ChunkCells = 32;

	public static void Add( GameMount mount, string path, SceneNode node, ObjectRef dataAsset, StaticGeometry geometry )
	{
		if ( dataAsset.IsNull ) return;
		var data = new TerrainDataInfo( dataAsset );
		if ( data.Heights.Length == 0 ) return;

		var layers = new TerrainLayerData[data.Layers.Length];
		for ( int i = 0; i < layers.Length; i++ )
			if ( !data.Layers[i].IsNull ) layers[i] = new TerrainLayerData( data.Layers[i] );

		var material = CreateMaterial( mount, path, data, layers );
		if ( material is null ) return;

		var world = node.World;
		var normalMatrix = Geometry.NormalMatrix( world );
		var tangent = Geometry.Direction( world, Space.Direction( new Vector3( 1, 0, 0 ) ) );
		int cells = data.Resolution - 1;
		var body = geometry.Body( "default" );

		for ( int z0 = 0; z0 < cells; z0 += ChunkCells )
		{
			int z1 = Math.Min( z0 + ChunkCells, cells );
			for ( int x0 = 0; x0 < cells; x0 += ChunkCells )
			{
				int x1 = Math.Min( x0 + ChunkCells, cells );
				AddChunk( data, world, normalMatrix, tangent, x0, z0, x1, z1, material, geometry, body );
			}
		}
	}

	static void AddChunk( TerrainDataInfo data, Matrix4x4 world, Matrix4x4 normalMatrix, Vector3 tangent,
		int x0, int z0, int x1, int z1, Material material, StaticGeometry geometry, PhysicsBodyBuilder body )
	{
		int cols = x1 - x0 + 1, rows = z1 - z0 + 1;
		var vertices = new Vertex[cols * rows];
		for ( int z = z0; z <= z1; z++ )
		{
			for ( int x = x0; x <= x1; x++ )
			{
				float h = data.Heights[z * data.Resolution + x] / TerrainDataInfo.HeightScale * data.Scale.y;
				var local = new Vector3( x * data.Scale.x, h, z * data.Scale.z );
				// Central differences in metres, clamped at the edges.
				int xm = Math.Max( x - 1, 0 ), xp = Math.Min( x + 1, data.Resolution - 1 );
				int zm = Math.Max( z - 1, 0 ), zp = Math.Min( z + 1, data.Resolution - 1 );
				float dhdx = (Height( data, xp, z ) - Height( data, xm, z )) / ((xp - xm) * data.Scale.x);
				float dhdz = (Height( data, x, zp ) - Height( data, x, zm )) / ((zp - zm) * data.Scale.z);
				var normal = new Vector3( -dhdx, 1, -dhdz );
				normal = System.Numerics.Vector3.Normalize( normal );
				var worldNormal = Geometry.Direction( normalMatrix, Space.Direction( normal ) );
				var position = world.Transform( Space.Position( local ) );
				vertices[(z - z0) * cols + (x - x0)] = new()
				{
					Position = position,
					Normal = worldNormal,
					Tangent = new( tangent.x, tangent.y, tangent.z, -1 ),
					TexCoord = new( x * data.Scale.x, z * data.Scale.z ), // terrain local metres
					Color = new Color32( 255, 255, 255, 255 )
				};
			}
		}

		int cellCols = cols - 1, cellRows = rows - 1;
		var indices = new List<int>(cellCols * cellRows * 6);
		for ( int z = 0; z < cellRows; z++ )
		{
			for ( int x = 0; x < cellCols; x++ )
			{
				if ( data.IsHole( x0 + x, z0 + z ) ) continue;
				int a = z * cols + x, b = a + 1, c = a + cols, d = c + 1;
				indices.Add( a ); indices.Add( b ); indices.Add( c );
				indices.Add( b ); indices.Add( d ); indices.Add( c );
			}
		}
		if ( indices.Count == 0 ) return;

		var bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
		geometry.Add( new StaticGeometry.Part( vertices, indices.ToArray(), bounds ), Transform.Zero, material, true );

		// Collision shares the rendered vertices.
		var physicsVertices = new Vector3[vertices.Length];
		for ( int i = 0; i < vertices.Length; i++ ) physicsVertices[i] = vertices[i].Position;
		var physicsIndices = new uint[indices.Count];
		for ( int i = 0; i < indices.Count; i++ ) physicsIndices[i] = (uint)indices[i];
		body.AddMesh( physicsVertices, physicsIndices, [] );
	}

	static float Height( TerrainDataInfo data, int x, int z ) => data.Heights[z * data.Resolution + x] / TerrainDataInfo.HeightScale * data.Scale.y;

	static Material CreateMaterial( GameMount mount, string path, TerrainDataInfo data, TerrainLayerData[] layers )
	{
		var material = Material.Create( $"{path}/terrain", "shaders/unity/terrain.shader" );
		material.Set( "g_vTerrainSize", new Vector4( Math.Max( data.Width, 1e-4f ), Math.Max( data.Depth, 1e-4f ), 0, 0 ) );

		var fallback = new TerrainLayerData[4];
		for ( int i = 0; i < 4; i++ )
			fallback[i] = i < layers.Length && layers[i] is not null ? layers[i] : null;

		for ( int i = 0; i < 4; i++ )
		{
			var layer = fallback[i];
			var diffuse = layer is null ? null : mount.LoadTexture( layer.Diffuse );
			material.Set( $"g_tLayer{i}Color", diffuse ?? Texture.White );
			var normal = layer is null ? null : mount.LoadTexture( layer.Normal );
			bool hasNormal = normal is not null && !normal.IsError;
			material.Set( $"g_bLayer{i}NormalIsSet", hasNormal );
			if ( hasNormal ) material.Set( $"g_tLayer{i}Normal", normal );
			material.Set( $"g_flLayer{i}NormalScale", hasNormal && layer is not null ? layer.NormalScale : 1 );
			if ( layer is not null )
			{
				material.Set( $"g_vTile{i}", new Vector4( Math.Max( layer.TileSize.x, 1e-4f ), Math.Max( layer.TileSize.y, 1e-4f ), layer.TileOffset.x, layer.TileOffset.y ) );
				material.Set( $"g_vRemapMin{i}", new Vector4( layer.DiffuseMin.x, layer.DiffuseMin.y, layer.DiffuseMin.z, 0 ) );
				material.Set( $"g_vRemapMax{i}", new Vector4( layer.DiffuseMax.x, layer.DiffuseMax.y, layer.DiffuseMax.z, 1 ) );
			}
			else
			{
				material.Set( $"g_vTile{i}", new Vector4( 1, 1, 0, 0 ) );
				material.Set( $"g_vRemapMin{i}", new Vector4( 0, 0, 0, 0 ) );
				material.Set( $"g_vRemapMax{i}", new Vector4( 1, 1, 1, 1 ) );
			}
		}

		var splat = mount.LoadTexture( data.AlphaTexture );
		bool useSplat = splat is not null && !splat.IsError;
		material.Set( "g_bUseSplat", useSplat );
		if ( useSplat ) material.Set( "g_tSplatMap", splat );
		return material;
	}
}
