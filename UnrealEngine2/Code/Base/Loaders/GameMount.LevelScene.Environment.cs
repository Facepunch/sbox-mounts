using Sandbox;
using Sandbox.Rendering;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed partial class LevelScene
	{
		Texture zoneLighting;

		void AddZoneLighting( GameObject world, UnrealBsp bsp, System.IO.Stream stream, Color fallback, byte skyZone )
		{
			var grid = bsp.ReadAmbientGrid( stream, package, fallback, skyZone );
			if ( grid is null ) return;

			var size = grid.Size;
			zoneLighting = Texture.CreateVolume( size.x, size.y, size.z * 6, ImageFormat.RGBA8888 )
				.WithName( $"{Host.Ident}/{RelativePath}/ambient" ).WithStaticUsage().WithData( grid.Pixels ).Finish();
			var min = ToEngine( grid.Bounds.Mins ) * Host.UnitsToInches;
			var max = ToEngine( grid.Bounds.Maxs ) * Host.UnitsToInches;
			var volume = world.AddComponent<LightProbeVolume>();
			volume.Bounds = new BBox( Vector3.Min( min, max ), Vector3.Max( min, max ) );
			volume.Texture = zoneLighting;
		}

		void AddEnvironment( GameObject world, UnrealZone zone )
		{
			if ( zone.Ambient != Color.Black ) world.AddComponent<AmbientLight>().Color = zone.Ambient;
			if ( !zone.DistanceFog || zone.FogRange.y <= zone.FogRange.x ) return;

			var fog = world.AddComponent<Fog>();
			fog.Mode = FogMode.Distance;
			fog.DistanceMetric = FogDistanceMetric.ViewDepth;
			fog.DistanceRange = zone.FogRange * Host.UnitsToInches;
			fog.ColorSource = FogColorSource.Constant;
			fog.Color = zone.FogColor;
			fog.SunLightingEnabled = false;
		}
	}
}
