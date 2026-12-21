using Sandbox;
using System;
using System.Linq;
using System.Collections.Generic;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed partial class LevelScene
	{
		struct TerrainVertex
		{
			[VertexLayout.Position] public Vector3 Position;
			[VertexLayout.Normal] public Vector3 Normal;
			[VertexLayout.TexCoord] public Vector2 UV;
			[VertexLayout.Color] public Color32 Color;
		}

		void AddTerrainSurface( ModelBuilder builder, UnrealTerrain terrain, Vector3[] points, int[] triangles, int[] gridIndices, string owner, int actorId )
		{
			var layer = Array.Find( terrain.Layers, l => l is { Material: not 0 } );
			if ( layer is null ) return;
			var vertices = new TerrainVertex[points.Length];
			var bounds = new BBox( points[triangles[0]], points[triangles[0]] );
			for ( int i = 0; i < triangles.Length; i += 3 )
			{
				int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
				var normal = Vector3.Cross( points[b] - points[a], points[c] - points[a] );
				vertices[a].Normal += normal;
				vertices[b].Normal += normal;
				vertices[c].Normal += normal;
			}
			var material = Graphics.IsAvailable ? CreateTerrainMaterial( terrain, owner, actorId ) : null;
			for ( int i = 0; i < points.Length; i++ )
			{
				int grid = gridIndices?[i] ?? i;
				ref var v = ref vertices[i];
				v.Position = points[i];
				v.Normal = v.Normal.Normal;
				v.Color = grid < terrain.Colors.Length ? terrain.Colors[grid] : Color32.White;
				v.UV = material is null ? layer.UV( terrain.Points[grid] ) : new Vector2(
					(grid % terrain.Width + 0.5f) / terrain.Width, (grid / terrain.Width + 0.5f) / terrain.Height );
				bounds = bounds.AddPoint( points[i] );
			}
			var mesh = new Mesh( material ?? WithVertexLighting( Host.LoadMaterial( package, layer.Material, owner ) ) );
			mesh.CreateVertexBuffer<TerrainVertex>( vertices.Length, vertices );
			mesh.CreateIndexBuffer( triangles.Length, triangles );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}

		readonly Dictionary<string, Model> foliageModels = new();

		void AddDecorations( GameObject world, UnrealTerrain terrain, string owner )
		{
			foreach ( var layer in terrain.Decorations )
			{
				if ( !layer.ShowOnTerrain || layer.Mesh == 0 || layer.DensityMap == 0 ) continue;
				if ( Host.GetByPath( Host.BitmapUri( package, layer.DensityMap, owner ) ) is not BitmapTexture bitmap ) continue;
				var mesh = package.ObjectPath( layer.Mesh, owner );
				var uri = Host.AssetUri( package, "models", mesh, "vmdl" );
				if ( !foliageModels.TryGetValue( uri, out var model ) )
				{
					if ( Host.GetByPath( uri ) is not StaticModel source ) continue;
					model = source.Build( Model.Builder.WithName( $"{Path}/foliage/{mesh}" ), surface: FoliageSurface ).Create();
					foliageModels.Add( uri, model );
				}
				var paint = layer.ColorMap == 0 ? null : (Host.GetByPath( Host.BitmapUri( package, layer.ColorMap, owner ) ) as BitmapTexture)?.Read();
				var yaw = new Random( layer.Seed );
				foreach ( var sector in terrain.Place( layer, bitmap.Read() ).GroupBy( plant => plant.Sector ) )
				{
					var obj = new GameObject( false, mesh ) { Parent = world, IsStatic = true };
					var batch = obj.AddComponent<TerrainFoliage>();
					batch.Model = model;
					batch.Fade = layer.Fade * Host.UnitsToInches;
					batch.Lighting = sector.Select( plant => terrain.DecorationColor( layer, plant.X, plant.Y, paint ) ).ToArray();
					batch.Instances = sector.Select( plant =>
					{
						var angles = ToEngine( plant.Normal ).EulerAngles;
						var rotation = layer.AlignToTerrain ? Rotation.From( angles.pitch + 90, angles.yaw, 0 ) : Rotation.Identity;
						if ( layer.RandomYaw ) rotation = Rotation.FromYaw( yaw.NextSingle() * 360 ) * rotation;
						return new Transform( ToEngine( plant.Position ) * Host.UnitsToInches, rotation, plant.Scale );
					} ).ToArray();
					obj.Enabled = true;
				}
			}
		}

		static Material FoliageSurface( Material source )
		{
			if ( source.ShaderName != WhiteSurface.ShaderName || source.GetTexture( "g_tColor" ) is not { } color ) return source;
			var material = Material.Create( $"{source.ResourcePath}/foliage", "shaders/ue2/foliage.shader" );
			material.Set( "g_tColor", color );
			material.SetFeature( "AlphaTest", source.GetFeature( "F_ALPHA_TEST" ) );
			material.SetFeature( "Translucent", source.GetFeature( "F_TRANSLUCENT" ) );
			material.SetFeature( "TwoSided", source.GetFeature( "F_RENDER_BACKFACES" ) );
			material.Set( "AlphaTestReference", source.GetVector4( "g_flAlphaTestReference" ).x );
			return material;
		}

		Material CreateTerrainMaterial( UnrealTerrain terrain, string owner, int actorId )
		{
			var material = Material.Create( $"{Host.Ident}/{RelativePath}/terrain{actorId}", "shaders/ue2/terrain.shader" );
			int count = 0;
			foreach ( var layer in terrain.Layers )
			{
				if ( layer is not { Material: not 0 } ) continue;
				if ( count > 0 )
				{
					if ( layer.AlphaMap == 0 || Host.GetByPath( Host.BitmapUri( package, layer.AlphaMap, owner ) ) is not BitmapTexture bitmap ) continue;
					var image = bitmap.Read();
					if ( image.Format is not (TextureFormat.Rgba8 or TextureFormat.P8) ) continue;
					int channel = image.Format == TextureFormat.P8 ? 0 : 3;
					var alpha = new byte[image.Pixels.Length / 4];
					for ( int i = 0; i < alpha.Length; i++ ) alpha[i] = image.Pixels[i * 4 + channel];
					var mask = Texture.Create( image.Width, image.Height, ImageFormat.I8 ).WithMips( image.Levels )
						.WithData( alpha ).WithStaticUsage().Finish();
					material.Set( $"g_tMask{count}", mask );
				}
				var color = Host.LoadMaterial( package, layer.Material, owner ).GetTexture( "g_tColor" ) ?? Texture.White;
				material.Set( $"g_tLayer{count}", color );
				material.Set( $"g_vLayerU{count}", Mapping( layer.U ) );
				material.Set( $"g_vLayerV{count}", Mapping( layer.V ) );
				count++;
			}
			material.Set( "g_nLayerCount", count );
			return material;

			Vector4 Mapping( Vector4 plane ) => new( new Vector3( plane.x, -plane.y, plane.z ) / Host.UnitsToInches, plane.w );
		}
	}
}
