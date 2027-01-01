using System;
using Sandbox.Rendering;

namespace Source1.Vtmb;

partial class MapLoader
{
	/// <summary>
	/// The world's fog comes from <c>worldspawn</c>. Bloodlines fogs the 3D skybox with the <c>sky_camera</c>'s own
	/// fog instead, at 16 times the distances; with the skybox built into the map one fog has to serve both, and the
	/// world's would bury the skybox, which sits beyond its far end. Maps with a 3D skybox therefore get no fog.
	/// </summary>
	private void BuildFog( BspFile bsp, GameObject root )
	{
		var world = bsp.Entities.FirstOrDefault( entity => entity.ClassName.Equals( "worldspawn", StringComparison.OrdinalIgnoreCase ) );
		if ( world?.Get( "fogenable" ) is null || bsp.SkyCamera is not null )
			return;
		CreateFog( root, world, 1, "fog", enabled: true );
	}

	/// <summary>
	/// DX8 linear fog: a ramp from <c>fogstart</c> to <c>fogend</c> along view depth, optionally blending two colours by
	/// view direction. The 2D sky is exempt from fog in Bloodlines. <paramref name="distanceScale"/> converts distances to
	/// main-world units (a <c>sky_camera</c>'s are in skybox units).
	/// </summary>
	private static Fog CreateFog( GameObject parent, MapEntity entity, float distanceScale, string name, bool enabled )
	{
		var fogObject = new GameObject( false, name )
		{
			Parent = parent,
			IsStatic = true
		};
		var fog = fogObject.AddComponent<Fog>();
		fog.Enabled = enabled;
		fog.FogEnabled = entity.Integer( "fogenable" ) != 0;
		fog.Mode = FogMode.Distance;
		fog.DistanceMetric = FogDistanceMetric.ViewDepth;
		var start = entity.Number( "fogstart" ) * distanceScale;
		var end = entity.Number( "fogend" ) * distanceScale;
		fog.DistanceRange = new Vector2( start, end > start ? end : start + 1 );
		fog.FalloffExponent = 1;
		fog.MaximumOpacity = 1;
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = ReadFogColor( entity, "fogcolor" );
		fog.DirectionalColorEnabled = entity.Integer( "fogblend" ) != 0;
		if ( fog.DirectionalColorEnabled )
		{
			fog.SecondaryColor = ReadFogColor( entity, "fogcolor2" );
			fog.ColorDirection = entity.Vector( "fogdir", Vector3.Forward ).Normal;
		}
		fog.SunLightingEnabled = false;
		fog.SkyAffect = 0;
		fogObject.Enabled = true;
		return fog;
	}

	private static Color ReadFogColor( MapEntity entity, string key )
	{
		var color = entity.Vector( key, new Vector3( 255, 255, 255 ) );
		return new Color32( (byte)Math.Clamp( color.x, 0, 255 ), (byte)Math.Clamp( color.y, 0, 255 ), (byte)Math.Clamp( color.z, 0, 255 ) ).ToColor( true );
	}
}
