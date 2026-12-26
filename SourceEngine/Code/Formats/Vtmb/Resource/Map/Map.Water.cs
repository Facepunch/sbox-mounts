using System;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace Source1.Vtmb;

partial class MapLoader
{
	private readonly Dictionary<Material, (VmtParameters Settings, SourceMaterial Source)> _waterParameters = [];

	private void BuildWaterSurfaces( GameObject parent, Dictionary<(Material Material, float Height, bool Above, int Region), MeshGroup> groups )
	{
		var index = 0;
		foreach ( var (key, mesh) in groups )
		{
			if ( mesh.Indices.Count == 0 )
				continue;
			var (settings, source) = _waterParameters[key.Material];
			var material = key.Material;
			if ( !key.Above && settings.Boolean( "$abovewater", true ) )
				material = source.CreateMaterial( $"{ResourcePrefix}/materials/water_underside_{index}.vmat" );
			var builder = Model.Builder;
			var bounds = AddMesh( builder, material, mesh );
			var child = new GameObject( false, "water surface" ) { Parent = parent, IsStatic = true };
			child.Tags.Add( "source1_water" );
			TagRegion( child, key.Region );
			var renderer = child.AddComponent<ModelRenderer>();
			renderer.Model = CreateModel( builder.WithViewBounds( bounds ), $"water_{index++}" );
			MarkSkybox( renderer );
			if ( !skybox && !settings.Boolean( "$forcecheap" ) )
			{
				var capture = child.AddComponent<SourceWater>();
				capture.Renderer = renderer;
				capture.Material = material;
				capture.Height = key.Height;
				capture.AboveWater = key.Above;
				capture.Reflect = !string.IsNullOrWhiteSpace( settings.String( "$reflecttexture", "_rt_WaterReflection" ) );
				capture.Refract = !string.IsNullOrWhiteSpace( settings.String( "$refracttexture", "_rt_WaterRefraction" ) );
				capture.ReflectSky = settings.Boolean( "$reflectskybox", true );
				capture.ReflectSkybox3D = capture.ReflectSky;
			}
			child.Enabled = true;
		}
	}

	private void BuildWaterFog( BspFile bsp, GameObject world )
	{
		var (nodes, root) = bsp.BuildWaterTree();
		if ( root == -1 )
			return;

		var map = world.AddComponent<SourceWaterMap>();
		map.Nodes = nodes;
		map.Root = root;
		var indices = nodes.SelectMany( node => new[] { node.Front, node.Back } ).Append( root )
			.Where( index => index < -1 ).Select( index => -index - 2 ).Distinct();
		foreach ( var index in indices )
		{
			var data = bsp.Water[index];
			if ( data.TexInfo == -1 )
				continue;
			var material = LoadWorldMaterial( bsp, bsp.TexInfos[data.TexInfo].TexData, -1 );
			if ( material is null || !_waterParameters.TryGetValue( material, out var water ) )
				continue;

			var settings = water.Settings;
			var bottom = settings.String( "$bottommaterial" );
			if ( !string.IsNullOrWhiteSpace( bottom ) )
			{
				var path = Host.ResolveContentPath( VmtFile.NormalizePath( bottom, ".vmt" ), ContentRoot );
				if ( path != null )
				{
					try
					{
						var source = Host.GetSourceMaterial( path );
						settings = new VmtParameters( VmtFile.SelectParameters( source.Source ), path );
					}
					catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException )
					{
						Warn( $"water bottom material '{bottom}' was not imported: {e.Message}" );
					}
				}
			}

			var child = new GameObject( false, "water fog" ) { Parent = world, IsStatic = true };
			var volume = child.AddComponent<SourceWaterVolume>();
			volume.Map = map;
			volume.Water = index;
			volume.Priority = 10;
			volume.BlendDistance = 0;
			volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
			var fog = child.AddComponent<Fog>();
			fog.FogEnabled = settings.Boolean( "$fogenable" );
			fog.Mode = FogMode.Distance;
			fog.DistanceMetric = FogDistanceMetric.ViewDepth;
			var start = settings.Float( "$fogstart" );
			var end = settings.Float( "$fogend", 1000 );
			fog.DistanceRange = new Vector2( start, end > start ? end : start + 1 );
			fog.FalloffExponent = 1;
			fog.ColorSource = FogColorSource.Constant;
			var color = settings.Vector( "$fogcolor", new Vector3( 0.1f, 0.15f, 0.2f ) );
			if ( color.x > 1f || color.y > 1f || color.z > 1f )
				color /= 255f;
			fog.Color = new Color( color.x, color.y, color.z );
			fog.SunLightingEnabled = false;
			fog.SkyAffect = 1;
			var overlay = settings.String( "$underwateroverlay" );
			if ( !string.IsNullOrWhiteSpace( overlay ) )
			{
				try
				{
					var path = Host.ResolveContentPath( VmtFile.NormalizePath( overlay, ".vmt" ), ContentRoot )
						?? throw new FileNotFoundException( overlay );
					var source = Host.GetSourceMaterial( path );
					child.AddComponent<SourceUnderwater>().Overlay = source.CreateMaterial( $"{ResourcePrefix}/materials/water_overlay_{index}.vmat", screenOverlay: true );
				}
				catch ( Exception e ) when ( e is FileNotFoundException or InvalidDataException or NotSupportedException or InvalidOperationException )
				{
					Warn( $"underwater overlay '{overlay}' was not imported: {e.Message}" );
				}
			}
			child.Enabled = true;
		}
	}
}
