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

	/// <summary>How far away water reflects all there is, in the game's units.</summary>
	const float MirrorDistance = 8192;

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

	/// <summary>Water. What it looks like is up to whatever draws it.</summary>
	public static MaterialDescription DescribeWater()
	{
		var material = Describe( "shaders/creation/water.shader" );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		return material;
	}

	/// <summary>Set what water looks like.</summary>
	public static void SetWater( RenderAttributes attributes, CreationMount host, WaterForm water )
	{
		float scale = host.Units.Scale;
		attributes.Set( "WaterShallow", ToVector( water.Shallow ) );
		attributes.Set( "WaterDeep", ToVector( water.Deep ) );
		attributes.Set( "WaterReflection", ToVector( water.Reflection ) );
		// All of these are as the game has them.
		float fogFar = Math.Max( water.FogFar, 1 ), fogSpan = water.FogFar - water.FogNear;
		attributes.Set( "WaterFog", new Vector3( fogFar * scale, (fogSpan > 0 ? fogSpan : 0.00001f) * scale, Math.Max( water.FogAmount * 4, 1 ) ) );
		attributes.Set( "WaterReflects", new Vector3( Math.Clamp( water.Reflectivity, 0, 1 ), Math.Clamp( water.Fresnel, 0, 1 ), Math.Clamp( water.ReflectionMagnitude, 0, 1 ) ) );
		attributes.Set( "WaterMirror", new Vector2( Math.Clamp( water.ReflectionDistance, 1, MirrorDistance - 1 ), MirrorDistance ) * scale );
		attributes.Set( "WaterSparkle", new Vector2( Math.Max( water.SparklePower, 1 ), water.SparkleMagnitude ) );
		attributes.Set( "WaterShine", new Vector3( water.RefractionMagnitude * scale, Math.Max( water.SunPower, 1 ), water.SunMagnitude ) );
		attributes.Set( "WaterDepthControl", water.DepthControl );

		if ( host.LoadTexture( water.Ripples )?.Texture is not { } ripples || water.RippleSpeeds.Count < 3 )
			return;
		var sizes = Vector3.Max( water.RippleSizes, Vector3.One ) * scale;
		attributes.Set( "WaterRipples", ripples );
		attributes.Set( "RippleScales", new Vector4( 1 / sizes.x, 1 / sizes.y, 1 / sizes.z, 0 ) );
		attributes.Set( "RippleStrengths", water.RippleStrengths );
		var (first, second, third) = (water.RippleSpeeds[0], water.RippleSpeeds[1], water.RippleSpeeds[2]);
		attributes.Set( "RippleSpeeds", new Vector4( first.x, first.y, second.x, second.y ) );
		attributes.Set( "RippleSpeedLast", third );
	}

	/// <summary>
	/// What the engine goes by for what's below the surface. The surface itself isn't drawn with it, and being opaque,
	/// it never has the engine draw everything again for what's seen through it.
	/// </summary>
	public static Material CreateWaterBody( WaterForm water )
	{
		var material = Material.Load( "materials/water/blue.water.vmat" ).CreateCopy();
		material.Set( "Opacity", 1f );
		material.Set( "UndersideOpacity", 1f );
		// The fog below. With the deep color, there would be nothing but black.
		material.Set( "WaterFogColor", ToVector( water.Shallow ) );
		return material;
	}

	static Vector3 ToVector( Color32 color ) => new( MathF.Pow( color.r / 255f, Gamma ), MathF.Pow( color.g / 255f, Gamma ), MathF.Pow( color.b / 255f, Gamma ) );
}
