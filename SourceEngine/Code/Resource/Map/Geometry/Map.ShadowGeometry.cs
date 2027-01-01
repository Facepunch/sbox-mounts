using System;
using static Source1.BspGeometry;

namespace Source1;

partial class MapLoader
{
	private List<Model> BuildHiddenShadowModels( BspFile bsp, int modelIndex, HashSet<int> brushIds = null )
	{
		var material = Material.Load( "materials/dev/reflectivity_30.vmat" );
		if ( material is null || material.IsError )
			throw new InvalidOperationException( $"{FullPath}: could not load the shadow blocker material." );
		var opaqueTextures = new Dictionary<int, bool>();
		var chunks = new Dictionary<Vector3, MeshGroup>();
		AddHiddenShadowFaces( bsp, modelIndex, brushIds ?? GetModelBrushes( bsp, modelIndex ), ChunkFor, IsOpaqueTexture );

		var result = new List<Model>( chunks.Count );
		int triangles = 0;
		foreach ( var chunk in chunks.Values )
		{
			if ( chunk.Indices.Count == 0 ) continue;
			var builder = Model.Builder;
			var (bounds, _) = BuildWorldMesh( builder, material, new[] { chunk }, addTraceMesh: false );
			result.Add( CreateWorldModel( builder.WithViewBounds( bounds ), $"shadow_faces_{modelIndex}_{result.Count}.vmdl" ) );
			triangles += chunk.Indices.Count / 3;
		}
		Log.Trace( $"{FullPath}: model {modelIndex} shadow blockers contain {triangles} shadow triangles in {result.Count} spatial chunks." );
		return result;

		MeshGroup ChunkFor( Vector3 point )
		{
			point /= WorldFragmentSize * 4;
			var cell = new Vector3( MathF.Floor( point.x ), MathF.Floor( point.y ), MathF.Floor( point.z ) );
			if ( !chunks.TryGetValue( cell, out var chunk ) )
				chunks.Add( cell, chunk = new MeshGroup( material ) );
			return chunk;
		}

		bool IsOpaqueTexture( int texture )
		{
			if ( !opaqueTextures.TryGetValue( texture, out var entry ) )
			{
				var surface = LoadWorldMaterial( bsp, texture, -1, material );
				entry = !surface.Flags.IsTranslucent && !surface.Flags.IsAlphaTest;
				opaqueTextures.Add( texture, entry );
			}
			return entry;
		}
	}

	private void AddShadowBlocker( List<Model> models, GameObject parent, bool enabled = true )
	{
		foreach ( var model in models )
		{
			var obj = new GameObject( false, "Source shadow blockers" )
			{
				Parent = parent,
				IsStatic = parent.IsStatic,
				LocalPosition = Vector3.Zero,
				LocalRotation = Rotation.Identity,
				LocalScale = Vector3.One
			};
			var renderer = obj.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderOptions.Game = false;
			renderer.RenderType = ModelRenderer.ShadowRenderType.TwoSided;
			obj.Enabled = enabled;
		}
	}
}
