using Sandbox;
using System;
using System.Globalization;

namespace SourceEngine2.Base;

abstract partial class GameMount
{
	static void CreateLocalLight( GameObject world, MapLoader.ObjectEntry entity, MapObjects objects )
	{
		var range = entity.GetValue( "range", entity.TypeName == "light_barn" ? 256f : 1024f );
		if ( !float.IsFinite( range ) || range <= 0 ) return;
		var color = LightColor( entity );
		if ( !((Vector3)color).IsFinite || color == Color.Black ) return;

		Light light;
		if ( entity.TypeName == "light_barn" )
		{
			light = CreateBarnLight( world, entity, range );
			if ( light is null ) return;
		}
		else if ( entity.TypeName == "light_rect" && RectangleSize( entity ) is { } size )
		{
			var area = Create( world, entity ).AddComponent<AreaLight>();
			area.Size = size;
			area.Radius = range;
			light = area;
		}
		else if ( entity.TypeName is "light_omni" or "light_omni2" )
		{
			var point = Create( world, entity ).AddComponent<PointLight>();
			point.Radius = range;
			light = point;
		}
		else
		{
			light = CreateSpotLight( world, entity, range );
		}

		objects.Register( entity, light.GameObject );
		light.LightColor = color;
		ConfigureLocalLight( light, entity );
	}

	static Vector2? RectangleSize( MapLoader.ObjectEntry entity )
	{
		// Source 2 stores half extents. Legacy Hammer maps store full dimensions and
		// may already include the cone's attenuation in their indexed lightmap.
		if ( entity.GetValue<int>( "directlight" ) == 3 && entity.GetValue( "baked_light_indexing", true )
			&& entity.GetValue( "bakelightindex", -1 ) is >= 0 and < 255 ) return null;

		var size = entity.GetValue<Vector3>( "size_params" );
		if ( size.IsFinite && size.x > 0 && size.y > 0 ) return new Vector2( size.x, size.y ) * 2;
		var legacy = new Vector2( entity.GetValue<float>( "lightsourcedim0" ), entity.GetValue<float>( "lightsourcedim1" ) );
		return legacy.IsFinite && legacy.x > 0 && legacy.y > 0 ? legacy : null;
	}

	static Light CreateBarnLight( GameObject world, MapLoader.ObjectEntry entity, float range )
	{
		// The opening is at the entity. Shear offsets the centre of the far plane in local Y/Z.
		var size = entity.GetValue( "size_params", new Vector3( 16, 16, 0.0625f ) );
		var shear = entity.GetValue<Vector2>( "shear" );
		var axis = new Vector3( range, shear.x, shear.y );
		if ( !size.IsFinite || size.x <= 0 || size.y <= 0 || size.z < 0 || !float.IsFinite( axis.Length ) ) return null;

		var go = Create( world, entity );
		if ( shear != Vector2.Zero ) go.LocalRotation *= Rotation.LookAt( axis );

		// A diverging beam projects its cookie through the opening. Only a parallel
		// beam keeps the picture the size of the emitter.
		var halfWidth = MathF.Min( size.x, size.y );
		var cookie = LightCookie( entity );
		if ( size.z > 0 && cookie is not null )
		{
			var spot = go.AddComponent<SpotLight>();
			spot.Radius = axis.Length;
			spot.ConeOuter = MathF.Atan2( halfWidth * (1 + range * size.z), spot.Radius ).RadianToDegree();
			spot.ConeInner = 0;
			spot.Cookie = cookie;
			return spot;
		}

		// Each half extent grows by size.z times itself per unit forward. The
		// renderer has one spread for both axes, so fit the narrower lit width.
		var softX = Math.Clamp( entity.GetValue( "soft_x", 0.25f ), 0, 1 );
		var softY = Math.Clamp( entity.GetValue( "soft_y", 0.25f ), 0, 1 );
		var inner = MathF.Min( size.x * (1 - softX), size.y * (1 - softY) );
		var area = go.AddComponent<AreaLight>();
		area.Size = new Vector2( size.x, size.y ) * 2;
		area.Radius = axis.Length;
		area.Texture = cookie;
		area.Spread = MathF.Max( 1, MathF.Atan2( inner * size.z * range, area.Radius ).RadianToDegree() );
		area.EdgeSharpness = size.z == 0 ? 1 : inner / halfWidth;

		// Source defines the emitter by its angular diameter 100 units past the opening.
		// ShadowHardness shrinks the emitter for shadows independently of the beam.
		var angle = entity.GetValue( "luminaire_shape", 1 ) == 0 ? 0 : entity.GetValue( "luminaire_size", 4f );
		var radius = 100 * MathF.Tan( Math.Clamp( angle, 0, 90 ).DegreeToRadian() * 0.5f );
		area.ShadowHardness = 1 - MathF.Min( 1, radius / MathF.Max( size.x, size.y ) );
		return area;
	}

	static SpotLight CreateSpotLight( GameObject world, MapLoader.ObjectEntry entity, float range )
	{
		var spot = Create( world, entity ).AddComponent<SpotLight>();
		spot.Radius = range;
		if ( entity.GetString( "lightcookie" ) is { } path && path.StartsWith( "mount://", StringComparison.Ordinal ) )
			spot.Cookie = entity.GetResource<Texture>( "lightcookie" );
		if ( entity.TypeName == "light_rect" )
		{
			spot.ConeInner = 80;
			spot.ConeOuter = 89;
		}
		else if ( entity.TypeName == "light_ortho" )
		{
			var size = new Vector2( entity.GetValue( "orthowidth", range ), entity.GetValue( "orthoheight", range ) );
			spot.ConeOuter = MathF.Atan2( size.Length * 0.5f, range ).RadianToDegree();
			spot.ConeInner = spot.ConeOuter;
		}
		else
		{
			spot.ConeInner = entity.GetValue( "innerconeangle", 45f );
			spot.ConeOuter = entity.GetValue( "outerconeangle", 60f );
		}
		return spot;
	}

	static Texture LightCookie( MapLoader.ObjectEntry entity )
	{
		var path = entity.GetString( "lightcookie" );
		if ( path?.StartsWith( "mount://", StringComparison.Ordinal ) != true ) return null;
		if ( !Graphics.IsAvailable ) return entity.GetResource<Texture>( "lightcookie" );
		return Texture.Load( $"{path}/projected.vtex", false ) is { IsError: false } cookie ? cookie : null;
	}

	static void ConfigureLocalLight( Light light, MapLoader.ObjectEntry entity )
	{
		// Only the sun's baked shadow mask is imported. Static-only local shadows still need an occluder.
		var area = entity.TypeName is "light_barn" or "light_rect";
		var shadows = entity.GetValue( "castshadows", area ? 1 : 0 );
		light.Shadows = shadows == 1 || (area && shadows == 2);

		if ( !entity.GetValue( "renderdiffuse", true ) ) light.Contribution &= ~Light.LightContribution.Diffuse;
		if ( entity.GetValue( "renderspecular", 1 ) == 0 ) light.Contribution &= ~Light.LightContribution.Specular;
		if ( entity.GetValue( "rendertransmissive", 1 ) == 0 ) light.Contribution &= ~Light.LightContribution.Transmissive;

		// Newer light entities store fog intensity in stops. Older lights use a linear multiplier.
		var modern = UsesExposure( entity );
		var mode = modern ? entity.GetValue<int>( "fog" ) : entity.GetValue( "foglighting", 2 );
		light.FogMode = mode < 2 ? Light.FogInfluence.Disabled :
			mode == 3 || entity.GetValue( "fogshadows", -1 ) == 0 ? Light.FogInfluence.WithoutShadows : Light.FogInfluence.Enabled;
		light.FogStrength = modern ? MathF.Pow( 2, entity.GetValue<float>( "fogstrength" ) ) : entity.GetValue( "fogcontributionstrength", 1f );
	}

	static bool UsesExposure( MapLoader.ObjectEntry entity ) => entity.TypeName is "light_omni2" or "light_rect" or "light_barn";

	static Color LinearColor( MapLoader.ObjectEntry entity, string key ) =>
		((Color32)entity.GetValue( key, Color.White )).ToColor( srgb: true );

	static Color LightColor( MapLoader.ObjectEntry entity )
	{
		// Source stores unlit emitters as -infinity EV. GetValue<float> would turn that into zero EV (full brightness).
		var brightness = entity.TypeName == "light_barn" ? 0f : 1f;
		if ( entity.GetString( "brightness" ) is { Length: > 0 } value &&
			(!float.TryParse( value, NumberStyles.Float, CultureInfo.InvariantCulture, out brightness ) || !float.IsFinite( brightness )) )
			return Color.Black;
		if ( UsesExposure( entity ) )
			brightness = MathF.Pow( 2, brightness ) * entity.GetValue( "brightnessscale", 1f );

		return (LinearColor( entity, "color" ) * brightness).WithAlpha( 1 );
	}
}
