// Crazy Taxi's draws as its PC renderer makes them (Shader/win32/CT_obj_ps.wpu, set up by FUN_00497A30), one texture
// times a colour, in display values: it renders without any sRGB conversion, so everything is worked out in those and
// only the result is made linear. That's the game's daylight; any other light of the scene (flashlights, lamps, flashes)
// comes on top of it, and decals lie over it.
//   lit:    colour = face * saturate( ambient factor * face * 0.4 + max( N.L, 0 ) * face ), light white, 0.4 ambient
//   gloss:  + specular colour * pow( N.H, 10 * mode ), added after the texture
//   plain:  colour = the face colour, or the vertices' own
//   result: by the draw's texture mode (TSP bits 6-7), as FUN_004074A0 sets it:
//           1, 3 texture * colour, its alpha too; 0 the texture alone;
//           2    the texture over the colour by its alpha, itself neither lit nor coloured: a car's glass, lamps and trim
//                over its paint. The texture's alpha isn't transparency in 0 and 2
import sbox.surface.v1;

public struct CrazyTaxiVaryings
{
	public float4 Color : COLOR0;
}

// Every see-through draw of the game writes depth too (ISP bit 26, "no depth write", is set in none of them)
[Features( FeatureSet.Sbox ), DepthWrite, VertexLayout( VertexLayout.Standard ), Stream( Stream.Color ), ShaderFlag( "NeedsLightProbe" )]
public struct CrazyTaxiLit : ISurface
{
	typealias Varyings = CrazyTaxiVaryings;

	// The PowerVR's filters, chosen per draw by its TSP word's filter bits: bilinear (mode 1, nearly every draw) or point
	[Sampler( Filter.Bilinear, Address.Wrap )] SamplerState g_Base;
	[Sampler( Filter.Point, Address.Wrap )] SamplerState g_Nearest;

	[Group( "Rendering" ), Feature, AlphaTest] bool F_ALPHA_TEST;
	[Group( "Rendering" ), Feature, Options( "Opaque | Translucent" ), Range( 0, 1 ),
		BlendMap( BlendMode.Opaque, BlendMode.Alpha )] int F_BLEND;
	[Group( "Rendering" ), Feature] bool F_UNLIT;
	[Group( "Rendering" ), Feature, TwoSided] bool F_RENDER_BACKFACES;

	// Not converted from sRGB: see above
	[Group( "Material", 10, 10 ), Opacity, TextureAttribute( "RepresentativeTexture" )] Texture2D g_tColor;
	// The face colour (R, G, B, A)
	[Group( "Material", 20, 10 )] float4 g_vTint = float4( 1, 1, 1, 1 );
	[Group( "Material", 20, 20 ), Range( 0, 1 )] float g_flAlphaRef = 0.5;
	// Flip U, flip V (mirrored repeat), clamp U, clamp V
	[Group( "Material", 20, 30 )] float4 g_vUvMode = float4( 0, 0, 0, 0 );
	// The texture's width and height, and 1 for point filtering (TSP filter mode 0)
	[Group( "Material", 20, 40 )] float2 g_vTexSize = float2( 1, 1 );
	[Group( "Material", 20, 50 )] float g_flPointFilter = 0;
	// The draw's ambient factor, specular colour, and specular power (0: none)
	[Group( "Material", 20, 60 )] float g_flAmbient = 0.75;
	[Group( "Material", 20, 70 )] float3 g_vSpecular = float3( 0, 0, 0 );
	[Group( "Material", 20, 80 )] float g_flPower = 0;
	// The texture mode, 0 to 3
	[Group( "Material", 20, 90 )] float g_flMode = 1;

	// Set on the scene by CrazyTaxiLight in the game's own maps; elsewhere the scene's lights light it
	[Attribute( "CrazyTaxiStage" )] float g_flStage = 0;
	[Attribute( "CrazyTaxiLightDir" )] float3 g_vLightDir = float3( 0, 0, 1 );

	// Clamped and mirrored axes keep the filter half a texel inside the texture, as the hardware's clamp and mirror do,
	// so the far edge (the rest of a texture sheet) never blends in; repeating axes wrap
	static float Axis( float t, float flip, float clampIt, float size )
	{
		float half = 0.5 / size;
		if ( clampIt > 0.5 ) return clamp( t, half, 1 - half );
		if ( flip > 0.5 )
		{
			float m = t - 2 * floor( t * 0.5 );
			return clamp( m > 1 ? 2 - m : m, half, 1 - half );
		}
		return t;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = float2( Axis( i.Uv.x, g_vUvMode.x, g_vUvMode.z, g_vTexSize.x ), Axis( i.Uv.y, g_vUvMode.y, g_vUvMode.w, g_vTexSize.y ) );
		float4 t = g_flPointFilter > 0.5 ? g_tColor.SampleGrad( g_Nearest, uv, ddx( i.Uv ), ddy( i.Uv ) )
			: g_tColor.SampleGrad( g_Base, uv, ddx( i.Uv ), ddy( i.Uv ) );
		// A draw's tint (a car's paint) colours the light on its faces, not the gloss; it comes in display values too
		float4 face = g_vTint * i.Varyings.Color * i.VertexTint;
		bool own = F_UNLIT || g_flStage > 0.5;
		bool alone = g_flMode < 0.5, over = g_flMode > 1.5 && g_flMode < 2.5;
		float alpha = alone || over ? face.a : t.a * face.a;
		if ( F_ALPHA_TEST && alpha < g_flAlphaRef ) discard;

		float3 normal = normalize( i.Normal );
		float3 color = face.rgb;
		float3 gloss = 0;
		if ( !F_UNLIT && own )
		{
			float3 light = normalize( g_vLightDir );
			float facing = dot( normal, light );
			color = face.rgb * saturate( face.rgb * ( g_flAmbient * 0.4 + max( facing, 0 ) ) );
			if ( g_flPower > 0 && facing > 0 )
				gloss = g_vSpecular * pow( max( dot( normal, normalize( light - i.CameraDirection ) ), 0 ), g_flPower );
		}
		float3 mixed = alone ? t.rgb : over ? lerp( color, t.rgb, t.a ) : t.rgb * color;
		float3 result = SrgbGammaToLinear( saturate( mixed + gloss ) );
		// What other lights light: the surface without the game's light on it
		float3 bare = alone ? t.rgb : over ? lerp( face.rgb, t.rgb, t.a ) : t.rgb * face.rgb;

		o.Albedo = own ? SrgbGammaToLinear( saturate( bare ) ) : result;
		o.Emission = own ? result : 0;
		o.Roughness = 1;
		o.Metalness = 0;
		o.Normal = normal;
		o.Opacity = ( F_BLEND != 0 || F_ALPHA_TEST ) ? saturate( alpha ) : 1;
		o.AlphaTestReference = g_flAlphaRef;
	}

	public float4 Shade<L : ISurfaceLighting>( SurfaceInput<Varyings> i, L lighting, inout SurfaceOutput o )
	{
		Evaluate( i, o );
		float3 color;
		if ( !F_UNLIT && g_flStage < 0.5 )
		{
			o = lighting.ApplyDecals( o );
			color = lighting.LightMaterial( o ).Color( o );
		}
		else
		{
			// Decals only change the bare colour, so the daylight takes the same share of them
			float3 day = o.Emission;
			SurfaceOutput daylit = o;
			daylit.Albedo = day;
			daylit.Emission = 0;
			daylit = lighting.ApplyDecals( daylit );
			o.Emission = 0;
			o = lighting.ApplyDecals( o );

			LightLayer layer = {};
			layer.Normal = o.Normal;
			layer.DiffuseNormal = o.Normal;
			// The engine's diffuse light is plain N.L at this roughness, which is what's taken off again for the sun
			layer.Roughness = 0.5;
			layer.GeometricRoughness = false;
			layer.SpecularColor = 0;
			layer.Indirect = false;
			// The scene's sun is the game's light, for what isn't the game's: it's in the daylight already. It has no shadows
			float3 sun = i.SunColor * saturate( dot( o.Normal, -normalize( i.SunDirection + float3( 0, 0, 1e-6 ) ) ) );
			float3 light = max( lighting.Light( layer ).Diffuse - sun, 0 );
			color = daylit.Albedo + o.Emission + o.Albedo * light;
		}
		if ( lighting.FogEnabled() ) color = lighting.Fog( color );
		return float4( lighting.VolumetricFog( color ), o.Opacity );
	}
}
