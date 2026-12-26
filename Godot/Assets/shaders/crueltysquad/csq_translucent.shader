// Cruelty Squad translucent surfaces (water, glass, the exit): like csq_generic, but blended. Back faces are culled as
// in Godot unless DoubleSided is on (the material's cull_disabled, e.g. water), so the exit is clear from inside.
// BlendKind picks the blend: 0 alpha (water, the exit), 1 additive (Godot's additive light effects), 2 multiply (the
// game's glass: Godot's subtract and multiply modes, with Tint set to the factor the scene behind is multiplied by).
import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), Translucent, ShaderFlag( "translucent" ), ShaderFlag( "NeedsLightProbe" )]
public struct CrueltySquadTranslucentSurface : ISurface
{
	[Sampler( Filter.Point, Address.Wrap )] SamplerState CsqPointWrap;
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState CsqSmoothWrap;

	typealias Varyings = NoVaryings;

	[Group( "Color" ), Opacity] Texture2D Color;
	[Group( "Color" ), Color] float4 Tint = float4( 1, 1, 1, 1 );
	[Group( "Color" )] bool Filtered = false;   // the Godot texture's filter flag: smooth and mipmapped, not point sampled
	// How a nearest-texel texture with mipmaps is read far off: the probes along the longer side of the pixel's footprint
	// (1, or 4 with Godot's anisotropic flag). 0 for one without mipmaps, which is point sampled at any distance.
	[Group( "Color" )] float MipProbes = 0;
	[Group( "Color" )] float2 UvScroll = float2( 0, 0 ); // uv per second, for the game's TIME-scrolled textures (the exit)
	// The game's water wobble: uv scaled by (1 + x·cos(uv.y·freq + phase + t·speed), 1 + y·sin(uv.x·freq + phase + t·speed)).
	// Ripple is (x, y, freq, speed); zero amplitudes leave the uv alone.
	[Group( "Color" )] float4 Ripple = float4( 0, 0, 0, 0 );
	[Group( "Color" )] float RipplePhase = 0;
	// Opacity from the colour instead of alpha, as the game's water does: saturate( (r + g) × AlphaFromColor ); 0 is off.
	[Group( "Color" )] float AlphaFromColor = 0;
	[Group( "Rendering" )] bool Unshaded;
	[Group( "Rendering" ), Range( 0, 1 )] float MetallicSpecular = 0.5;   // Godot metallic_specular: 0 reflects nothing
	[Group( "Rendering" ), Feature, TwoSided] bool DoubleSided;
	[Group( "Rendering" ), Feature, Options( "Alpha | Additive | Multiply" ), Range( 0, 2 ), BlendMap( BlendMode.Alpha, BlendMode.Additive, BlendMode.Multiply )] int BlendKind;
	[Group( "Emission" ), Color] float3 EmissionColor = float3( 0, 0, 0 );
	// Godot's dithered distance fade (the exit, the laser dot, lit windows): from DitherFade.x to DitherFade.y (world units
	// of view depth, either way round) the surface goes from gone to whole, through a 4×4 Bayer pattern. Off while equal.
	[Group( "Rendering" )] float2 DitherFade = float2( 0, 0 );

	// The club's strobe lights (Bonus4, see CrueltySquadStrobes): where each is and its range (w, 0 when off), and its
	// light this tick (linear), below zero while it takes light away as Godot's negative lights do.
	[Attribute( "CsqStrobe0" )] float4 CsqStrobe0 = float4( 0, 0, 0, 0 );
	[Attribute( "CsqStrobe1" )] float4 CsqStrobe1 = float4( 0, 0, 0, 0 );
	[Attribute( "CsqStrobeLight0" )] float3 CsqStrobeLight0 = float3( 0, 0, 0 );
	[Attribute( "CsqStrobeLight1" )] float3 CsqStrobeLight1 = float3( 0, 0, 0 );

	float3 StrobeFrom( float4 strobe, float3 light, float3 position, float3 normal )
	{
		float3 to = strobe.xyz - position;
		float away = max( length( to ), 0.001 );
		return strobe.w > 0 ? light * saturate( 1 - away / max( strobe.w, 0.001 ) ) * saturate( dot( normal, to / away ) ) : float3( 0, 0, 0 );
	}

	float3 Strobes( float3 position, float3 normal )
	{
		return StrobeFrom( CsqStrobe0, CsqStrobeLight0, position, normal ) + StrobeFrom( CsqStrobe1, CsqStrobeLight1, position, normal );
	}

	// The game's dither: the pixel stays where the fade reaches its cell's threshold.
	float CsqDitherLimit( float2 pixel )
	{
		static const float limits[16] = { 0.0625, 0.5625, 0.1875, 0.6875, 0.8125, 0.3125, 0.9375, 0.4375,
			0.25, 0.75, 0.125, 0.625, 1.0, 0.5, 0.875, 0.375 };
		uint2 cell = uint2( pixel ) % 4;
		return limits[cell.x + cell.y * 4];
	}

	float2 CsqUv( SurfaceInput<Varyings> i )
	{
		float2 uv = i.Uv + UvScroll * i.Time;
		float wave = RipplePhase + i.Time * Ripple.w;
		float2 scale = float2( 1 + Ripple.x * cos( i.Uv.y * Ripple.z + wave ), 1 + Ripple.y * sin( i.Uv.x * Ripple.z + wave ) );
		return uv * scale;
	}

	// The colour texture as Godot's GLES3 renderer reads it. Without its filter flag a texture is nearest-texel only while
	// magnified: shrunk, one with mipmaps is still smoothed (trilinear, whatever the flag says), and the mip is picked for
	// the pixel's narrow side with probes along the long one. A point sampler picks it for the long side instead, which
	// turns the ground a few metres off into coarse blocks.
	float4 CsqColor( SurfaceInput<Varyings> i )
	{
		float2 uv = CsqUv( i );
		if ( Filtered ) return i.Sample( Color, uv, CsqSmoothWrap );
		if ( MipProbes < 1 ) return i.Sample( Color, uv, CsqPointWrap );

		float2 size = float2( Color.Size() );
		float across = length( i.UvDdx * size );
		float down = length( i.UvDdy * size );
		float2 along = across > down ? i.UvDdx : i.UvDdy;
		float longer = max( max( across, down ), 0.00001 );
		float shorter = max( min( across, down ), 0.00001 );
		float probes = clamp( ceil( longer / shorter ), 1.0, MipProbes );
		float level = log2( longer / probes );

		float4 sum = float4( 0, 0, 0, 0 );
		for ( int p = 1; p <= int( probes ); p++ )
		{
			float2 at = uv + along * ( float( p ) / ( probes + 1.0 ) - 0.5 );
			sum += level > 0 ? i.SampleLevel( Color, at, level, CsqSmoothWrap ) : i.SampleLevel( Color, at, 0, CsqPointWrap );
		}
		return sum / probes;
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 color = CsqColor( i ) * Tint;

		o.Albedo = color.rgb;
		o.Opacity = AlphaFromColor > 0 ? saturate( ( color.r + color.g ) * AlphaFromColor ) : color.a;
		o.Metalness = 0;
		o.Roughness = 1;
		o.Unlit = Unshaded;
		o.Fog = !Unshaded;   // Godot fogs nothing unshaded: the lit windows shine through it
		o.Specular = MetallicSpecular > 0;
		o.Emission = EmissionColor;
		if ( !Unshaded )
		{
			// Lit by the standard model, so the light the strobes take away comes off the colour instead.
			float3 strobes = Strobes( i.Position, i.Normal );
			o.Emission += o.Albedo * max( strobes, float3( 0, 0, 0 ) );
			o.Albedo *= saturate( 1 + min( strobes, float3( 0, 0, 0 ) ) );
		}

		if ( DitherFade.x != DitherFade.y )
		{
			float depth = dot( i.Position - i.Camera, i.CameraDirection );
			// smoothstep, which isn't defined for a fade that goes out with distance (x beyond y).
			float part = saturate( ( depth - DitherFade.x ) / ( DitherFade.y - DitherFade.x ) );
			float fade = part * part * ( 3 - 2 * part );
			if ( fade < CsqDitherLimit( i.ScreenPosition.xy ) )
				o.Coverage = 0;
		}

		if ( BlendKind == 2 )
		{
			// What's behind is multiplied by this colour: unlit, and fogged the way multiplying overlays are.
			o.Unlit = true;
			o.Emission = 0;
			o.Opacity = 1;
			o.Specular = false;
			o.OverlayMode = 5;
		}
	}
}
