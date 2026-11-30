using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Describes the materials of what worldspaces are made of.
/// </summary>
static class WorldMaterials
{
	/// <summary>How many textures a quadrant of land can have.</summary>
	public const int MaxLandLayers = 8;

	const float Gamma = 2.2f;

	static MaterialDescription Describe( string shader )
	{
		var material = new MaterialDescription( shader );
		material.UseLightProbe();
		material.Set( "g_bFogEnabled", true );
		return material;
	}

	/// <summary>The land of a quadrant, from the bottom up.</summary>
	public static MaterialDescription DescribeLand( CreationMount host, IReadOnlyList<LandTexture> layers )
	{
		var material = Describe( "shaders/creation/land.shader" );
		for ( int i = 0; i < MaxLandLayers; i++ )
		{
			var layer = i < layers.Count ? layers[i] : null;
			material.Set( $"g_tColor{i}", host.LoadTexture( layer?.Color ) ?? MaterialTexture.White );
			material.Set( $"g_tNormal{i}", host.LoadTexture( layer?.Normal ) ?? MaterialTexture.FlatNormal );
		}
		material.Set( "g_flLayers", (float)Math.Min( layers.Count, MaxLandLayers ) );
		material.Set( "g_flGlossiness", layers.Count > 0 ? layers.Average( x => x.Glossiness ) : 30 );
		return material;
	}

	/// <summary>Land that's seen from afar.</summary>
	public static MaterialDescription DescribeDistantLand( CreationMount host, SurfaceMaterial surface )
	{
		var textures = surface.Textures.ToArray();
		var material = Describe( "shaders/creation/distant_land.shader" );
		material.Set( "g_tColor", host.LoadTexture( textures[0] ) ?? MaterialTexture.White );
		material.Set( "g_tNormal", host.LoadTexture( textures[1] ) ?? MaterialTexture.FlatNormal );
		material.Set( "g_tNoise", host.LoadTexture( "textures/terrain/noise.dds" ) ?? MaterialTexture.White );
		return material;
	}

	/// <summary>Objects that are seen from afar.</summary>
	public static MaterialDescription DescribeDistantObjects( CreationMount host, SurfaceMaterial surface )
	{
		var textures = surface.Textures.ToArray();
		var material = Describe( "shaders/creation/distant_objects.shader" );
		material.SetFeature( "F_RENDER_BACKFACES", surface.DoubleSided ? 1 : 0 );
		SetAlphaTest( material, surface );
		material.Set( "g_tColor", host.LoadTexture( textures[0] ) ?? MaterialTexture.White );
		material.Set( "g_tNormal", host.LoadTexture( textures[1] ) ?? MaterialTexture.FlatNormal );
		return material;
	}

	/// <summary>Trees that are seen from afar.</summary>
	public static MaterialDescription DescribeDistantTrees( CreationMount host, string texture )
	{
		var material = Describe( "shaders/creation/distant_trees.shader" );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		material.SetFeature( "F_ALPHA_TEST", 1 );
		material.Set( "g_flAlphaTestReference", 0.5f );
		material.Set( "g_tColor", host.LoadTexture( texture ) ?? MaterialTexture.White );
		return material;
	}

	public static MaterialDescription DescribeGrass( CreationMount host, SurfaceMaterial surface )
	{
		var textures = surface.Textures.ToArray();
		var material = Describe( "shaders/creation/grass.shader" );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		SetAlphaTest( material, surface );
		material.Set( "g_flClamp", surface.ClampsTexCoords ? 1f : 0f );
		material.Set( "g_tColor", host.LoadTexture( textures[0] ) ?? MaterialTexture.White );
		return material;
	}

	static void SetAlphaTest( MaterialDescription material, SurfaceMaterial surface )
	{
		material.SetFeature( "F_ALPHA_TEST", surface.AlphaTest ? 1 : 0 );
		if ( surface.AlphaTest )
			material.Set( "g_flAlphaTestReference", Math.Clamp( surface.AlphaThreshold, 0.01f, 0.99f ) );
	}

	/// <summary>Water that's a mesh. What it looks like is up to whatever draws it.</summary>
	public static MaterialDescription DescribeWater()
	{
		var material = new MaterialDescription( "shaders/creation/water.shader" );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		return material;
	}

	/// <summary>Set what a mesh of water looks like.</summary>
	public static void SetWater( RenderAttributes attributes, Units units, WaterForm water )
	{
		attributes.Set( "WaterShallow", ToVector( water.Shallow ) );
		attributes.Set( "WaterDeep", ToVector( water.Deep ) );
		attributes.Set( "WaterFog", new Vector2( water.FogNear, Math.Max( water.FogFar, water.FogNear + 1 ) ) * units.Scale );
	}

	/// <summary>The engine's water, with the looks of a form.</summary>
	public static Material CreateWaterBody( Units units, WaterForm water )
	{
		var material = Material.Load( "materials/water/blue.water.vmat" ).CreateCopy();
		var (shallow, deep) = (ToVector( water.Shallow ), ToVector( water.Deep ));
		material.Set( "SurfaceColor", shallow );
		material.Set( "UndersideColor", shallow );
		material.Set( "Opacity", 0.25f );
		material.Set( "WaterFogColor", deep );
		material.Set( "WaterFogDepthRange", new Vector2( water.FogNear, Math.Max( water.FogFar, water.FogNear + 1 ) ) * units.Scale );
		return material;
	}

	static Vector3 ToVector( Color32 color ) => new( MathF.Pow( color.r / 255f, Gamma ), MathF.Pow( color.g / 255f, Gamma ), MathF.Pow( color.b / 255f, Gamma ) );
}
