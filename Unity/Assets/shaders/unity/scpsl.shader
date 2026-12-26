import sbox.surface.v1;

// SCP: Secret Laboratory's surfaces: the standard shader plus what its Shader Graphs do (layers painted by vertex colour,
// tints, snow, frost decals that thin out, fog over pits, randomly stained planks).

public struct ScpSlVaryings
{
	public float4 Color : COLOR0;
	public float3 Box : TEXCOORD5;         // a fog box's half size on each axis (all its vertices are corners)
	public float Height : TEXCOORD6;       // a plant's height up its own mesh, in metres
}

[Stream( Stream.Color )]
public struct ScpSl : ISurface
{
	typealias Varyings = ScpSlVaryings;

	[Feature, AlphaTest] bool AlphaTest;
	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool Additive;
	// HDRP's transparency that keeps its specular: the diffuse light fades with the alpha, the reflections don't
	[Feature, Blend( BlendMode.Premultiplied )] bool Premultiplied;
	[Feature, TwoSided] bool RenderBackfaces;
	bool Unlit;
	bool Water;

	[Srgb, TextureAttribute( "RepresentativeTexture" )] Texture2D Color;
	Texture2D Normal;
	Texture2D GlossMap;
	Texture2D OcclusionMap;
	bool UseGlossMap;
	float OcclusionStrength;
	[Srgb] Texture2D Emission;
	Texture2D Mask; // HDRP: metalness, occlusion, detail mask and smoothness
	bool HasMask;
	// Or each in its own map, read from red: Autodesk Interactive's roughness (not smoothness) and metalness
	Texture2D RoughnessMap;
	Texture2D MetalnessMap;
	bool HasRoughnessMap;
	bool HasMetalnessMap;
	// Unity decodes each texture by its own colour space, so a mask may have been saved as a colour, or a colour as data
	bool ColorLinear;
	bool EmissionLinear;
	bool NormalSrgb;
	bool MaskSrgb;
	bool GlossMapSrgb;
	bool OcclusionMapSrgb;
	bool RoughnessMapSrgb;
	bool MetalnessMapSrgb;
	bool LayerHeightSrgb;
	bool Layer1ColorLinear;
	bool Layer2ColorLinear;
	bool Layer3ColorLinear;
	bool Layer1NormalSrgb;
	bool Layer2NormalSrgb;
	bool Layer3NormalSrgb;
	bool Layer1MaskSrgb;
	bool Layer2MaskSrgb;
	bool Layer3MaskSrgb;
	bool SnowColorLinear;
	bool SnowNormalSrgb;
	bool SnowHeightSrgb;
	bool SnowGlitterSrgb;
	bool SnowNoiseSrgb;
	bool SnowGrungeSrgb;
	bool SnowPaintSrgb;

	float4 TexCoordTransform = float4( 1, 1, 0, 0 );
	float4 MainColor = 1;
	float4 DepthColor = float4( 0, 0, 0, 1 );
	float3 EmissionColor;
	// Or pulsing from it to this colour and back, so many times a second; at none it rests halfway
	bool Pulse;
	float3 PulseColor;
	float PulseFrequency;
	float NormalStrength;
	float Metalness;
	float Roughness = 0.5;
	float AlphaTestReference = 0.5;
	bool OpacityRamped;
	float2 OpacityRamp = float2( 0, 1 );   // where a smoothstep on one minus the vertex colour's green starts and ends
	float4 MaskRemap = float4( 0, 1, 0, 1 ); // metalness and smoothness ranges that the mask spans
	float2 OcclusionRemap = float2( 0, 1 );

	// Up to three more layers over the base, each where the mesh's vertex colour has its channel (red, green, blue), with a
	// height map breaking up where they meet
	bool Layered;
	Texture2D LayerHeight;
	float2 LayerEdges = float2( 0.15, 0.45 );
	[Srgb] Texture2D Layer1Color;
	Texture2D Layer1Normal;
	Texture2D Layer1Mask;
	[Srgb] Texture2D Layer2Color;
	Texture2D Layer2Normal;
	Texture2D Layer2Mask;
	[Srgb] Texture2D Layer3Color;
	Texture2D Layer3Normal;
	Texture2D Layer3Mask;
	float3 LayerNormalStrength = 1;
	// HCZ's grungy concrete: red darkens the base instead of laying a texture, each channel meets the height map its own
	// way, the layers' bumps add to the base's, and only the base's mask is read
	bool LayerGrunge;

	// Snow piles: their colour and normal projected from the world's axes (1 m and 2 m), and a glitter mask's green, at
	// 1.5 a metre, is both their smoothness and their metalness, so they sparkle
	bool SnowTriplanar;

	// The lobby's tiles: vertex red cracks them (the first layer's textures), and vertex green, broken up by the layer
	// height map at a tiling of its own, tints them where the mask's blue is, by a contrast (PaintContrast)
	bool LobbyTiles;
	float2 LobbyBlendTiling = 1;

	// A colour laid over the texture as an overlay blend, which turns its middle grey into the colour
	bool Tinted;
	float3 TintColor = 1;
	float TintOpacity = 1;                 // how much of the overlay is laid on
	bool TintMultiply;                     // multiplied in instead of overlaid
	// Or a colour multiplied in where the colour texture's alpha is
	bool TintMasked;
	// Or paint, multiplied in where the mask's red and the red vertex colour are, which isn't metal. What's bare keeps its
	// smoothness only where it's high, by a contrast.
	bool TintPainted;
	float PaintContrast = 1;
	// Or cables: their sheath takes the vertex colour and their rings the tint, by bands of the mask's blue; their
	// smoothness by the same contrast
	bool TintCable;

	// Snow (the surface's Snow_Shader): on what faces up, eaten into by grime and noise projected along the world's axes,
	// kept to the high parts of a height map, and, on sidewalks, to where the vertex colour lays it. It glitters: its
	// smoothness and metalness come from a glitter mask
	bool Snowy;
	[Srgb] Texture2D SnowColor;
	Texture2D SnowNormal;
	Texture2D SnowHeight;
	Texture2D SnowGlitter;
	Texture2D SnowNoise;
	Texture2D SnowGrunge;
	Texture2D SnowPaint;
	float2 SnowFacing = float2( 0, 1 );    // the smoothstep on how far up the surface faces, less the grime
	float2 SnowHeightRamp = float2( 0, 1 ); // and on the height map, after its contrast
	float SnowHeightContrast = 1;
	float SnowNoiseScale = 0.4;            // the noise's repeats per metre
	float SnowAmount = 1;
	float SnowNormalStrength = 1;
	bool SnowByVertexColor;                // and only where the vertex colour's red is

	// A fog that thickens with how far the scene lies behind the surface, as over a bottomless pit
	bool DepthFog;
	float DepthFogScale = 1;               // per metre behind
	float DepthFogPower = 1;
	float2 DepthFogFade;                   // the metres from the camera over which the fog comes in, if they differ
	float2 DepthFogDistance;               // the colour fades away from this many metres over that many more, if any
	// Fog filling a cube: the scene's depth below its middle, in cube widths (the pocket dimension's pit)
	bool DepthFogCube;

	// Soft body vertex animation (VertexAnimation.cs): world offsets in inches and world normals, a column a vertex, found
	// by the second uv packed into its colour, and a row a frame
	bool Vat;
	Texture2D VatOffset;
	Texture2D VatNormal;
	float4 VatFrames = float4( 1, 0, 0, -1 ); // frame count, wraps a second, start time, frame shown (-1 to play)
	bool VatInterpolate;
	[Sampler( Filter.Point, Address.Wrap )] SamplerState VatSampler;

	// A shaft of light through haze: glows by the emission colour where it faces the view, through scrolling noise,
	// thicker the more scene lies behind it (up to 5 m), and fades in away from the camera
	bool LightShaft;
	Texture2D ShaftNoise;
	bool ShaftNoiseSrgb;
	float ShaftIntensity = 1;
	float ShaftFresnel = 1;                // the power on how far a face is turned from the view
	float ShaftSpeed;                      // the noise's scroll across, per second
	float ShaftDepth = 1;                  // metres of scene behind for full strength
	float ShaftNear;                       // metres from the object's origin to the camera before it fades in

	// Parallax: the colour seen through the surface, shifted by a height and the view, with a glowing pattern behind it
	// (bent by the normal map), which shows where it's brighter and glows. Mask and normal tile on their own.
	bool Parallax;
	Texture2D ParallaxHeight;
	[Srgb] Texture2D ParallaxMap;
	bool ParallaxHeightSrgb;
	bool ParallaxMapLinear;
	float ParallaxOffset;                  // the height's depth, in hundredths of the texture
	float2 ParallaxTile;
	float ParallaxDistortion;
	float4 ParallaxMapTransform = float4( 1, 1, 0, 0 );
	float3 ParallaxGlow;                   // the pattern's colour, before it's limited to white for the surface

	// CASSIE's buttons: unlit, each glowing in turn along a ramp of blues, by its distance from the world's origin and time
	bool CassieButton;

	// CASSIE's strips of downlights: a light every so many tiles along v (the rest cut away), lit by a wave running along
	// them that wraps every so many
	bool CassieStrip;
	float4 StripWave;                      // the wave's frequency and speed, how often it wraps, and the lights' spacing
	float2 StripSmooth;                    // where a smoothstep on the wave starts and ends

	// The nuke room's side panels: lights in three groups, by the red, green and blue of a mask, each flickering by its own
	// noise over time
	bool NukePanel;
	Texture2D FlickerMask;
	bool FlickerMaskSrgb;
	float FlickerSpeed = 1;

	// The pocket dimension's crates rot into its texture, by a noise over the world and the green vertex colour, laid over
	// a blend texture and given a contrast
	bool PocketRot;
	[Srgb] Texture2D PocketTexture;
	[Srgb] Texture2D PocketBlend;
	bool PocketTextureLinear;
	bool PocketBlendLinear;
	float PocketTile = 1;                  // the pocket texture's repeats: over the uv for crates, per metre for its walls
	float3 PocketNoise;                    // the noise's scale, strength and offset
	float3 PocketRange;                    // the blend's floor and ceiling, then its contrast

	// Its walls and floor: projected along the world's axes, and swelling out from their middle by a scrolling texture
	bool PocketWorld;
	[Srgb] Texture2D PocketWarp;
	bool PocketWarpLinear;
	float2 PocketWarpScale;                // the swell, and how much more of it where the green vertex colour is
	float PocketSmoothness;
	[Sampler( Filter.Bilinear, Address.Wrap )] SamplerState PocketWarpSampler;

	// Leaves and snow piles: light from behind comes through them, as through a thin sheet. The mask's blue (or the
	// thickness map) is how thick they are, and
	// the profile's shape how much each colour fades through the thickest part. A stem gets thicker from a height up its
	// mesh, over a spread.
	bool Foliage;
	float3 FoliageShape;                   // the thickest part over the profile's scattering distance, per colour
	bool FoliageByHeight;
	float2 FoliageHeight;                  // where the stem starts to thicken, and over how far
	bool HasThickness;                     // a snow pile has its own thickness map, the red of it
	Texture2D Thickness;

	static float3 CassieGlow( float t )
	{
		float3 key = saturate( (t - float3( 0.276478, 0.311772, 0.641184 )) * float3( 28.33336, 3.035714, 16.19346 ) );
		float3 color = lerp( key.x * float3( 0.097285, 4.280295, 6.874818 ), float3( 0.029705, 2.142938, 6.297489 ), key.y );
		return color * (1 - key.z);
	}

	// Wooden props: in the atlas's band of planks, each object shows its own stretch of them, stained its own shade of wood
	bool WoodRandom;

	static float Hash( float2 p )
	{
		return frac( sin( dot( p, float2( 12.9898, 78.233 ) ) ) * 43758.5469 );
	}

	/// The stain: Shader Graph's gradient, pale to dark brown and back to a warmer brown.
	static float3 WoodStain( float t )
	{
		float3 c = lerp( float3( 1, 0.968, 0.9387 ), float3( 0.5094, 0.3412, 0.2235 ), saturate( t * 3.6559 ) );
		c = lerp( c, float3( 0.2453, 0.1933, 0.1655 ), saturate( (t - 0.2735) * 2.8814 ) );
		c = lerp( c, float3( 0.1981, 0.1235, 0.0906 ), saturate( (t - 0.6206) * 4.4155 ) );
		return lerp( c, float3( 0.4717, 0.2724, 0.1891 ), saturate( (t - 0.8471) * 6.9386 ) );
	}

	/// Shader Graph's simple noise along one axis: three octaves of value noise, the coarsest strongest.
	static float SimpleNoise( float x, float scale )
	{
		float sum = 0;
		for ( int octave = 0; octave < 3; octave++ )
		{
			float p = x * scale / exp2( octave ), cell = floor( p ), f = frac( p );
			f = f * f * (3 - 2 * f);
			sum += lerp( Hash( float2( cell, octave ) ), Hash( float2( cell + 1, octave ) ), f ) * 0.125 * exp2( octave );
		}
		return sum;
	}

	/// The nuke panel's gradient: black, a dim grey at 0.41, white from 0.49, blended in Oklab.
	static float Flicker( float n )
	{
		float l = lerp( saturate( n * 2.4615 ) * 0.0625, 1, saturate( (n - 0.40626) * 11.636 ) );
		return l * l * l;
	}

	/// Shader Graph's gradient noise, between -0.5 and 0.5.
	static float GradientNoise( float2 p )
	{
		float2 cell = floor( p ), f = frac( p );
		float d00 = dot( GradientAt( cell ), f ), d01 = dot( GradientAt( cell + float2( 0, 1 ) ), f - float2( 0, 1 ) );
		float d10 = dot( GradientAt( cell + float2( 1, 0 ) ), f - float2( 1, 0 ) ), d11 = dot( GradientAt( cell + 1 ), f - 1 );
		f = f * f * f * (f * (f * 6 - 15) + 10);
		return lerp( lerp( d00, d01, f.y ), lerp( d10, d11, f.y ), f.x );
	}

	static float2 GradientAt( float2 cell )
	{
		float h = Hash( cell );
		return normalize( float2( h - floor( h + 0.5 ), h - 0.5 ) );
	}

	/// The object's random number, from where it is, in the red of a vertex colour its mesh doesn't have. The pocket
	/// dimension swells: its mesh stands upright, so its own xy, which Unity scales, is the world's horizontal.
	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		float3 origin = v.ObjectOrigin / 39.37;
		if ( WoodRandom ) values.Color.r = Hash( float2( Hash( origin.xz ), Hash( origin.yz ) ) );
		if ( CassieButton ) values.Color.r = frac( length( origin ) );
		if ( LightShaft ) values.Color.xyz = v.ObjectOrigin;
		if ( Vat )
		{
			// Labs' frames: each a row further back from the vertex's own, blended into the next
			float4 packed = round( values.Color * 255 );
			float2 lookup = float2( packed.r * 256 + packed.g, packed.b * 256 + packed.a ) / 65535;
			values.Color = 1;
			float frames = VatFrames.x;
			float time = frac( (v.Time - VatFrames.z) * VatFrames.y ) * frames;
			float frame = VatFrames.w < 0 ? floor( time ) + 1 : VatFrames.w;
			float2 a = float2( lookup.x, lookup.y - frac( (frame - 1) / frames ) );
			float2 b = float2( lookup.x, lookup.y - frac( frame / frames ) );
			float blend = VatInterpolate && VatFrames.w < 0 ? frac( time ) : 0;
			v.Position += lerp( VatOffset.SampleLevel( VatSampler, a, 0 ).xyz, VatOffset.SampleLevel( VatSampler, b, 0 ).xyz, blend );
			v.Normal = normalize( lerp( VatNormal.SampleLevel( VatSampler, a, 0 ).xyz, VatNormal.SampleLevel( VatSampler, b, 0 ).xyz, blend ) );
		}
		if ( DepthFog )
		{
			// Only a box lined up with the world has its half size here; a turned one gets none, as if flat
			float3 normal = abs( v.Normal ), tangent = abs( v.TangentU );
			bool lined = max( normal.x, max( normal.y, normal.z ) ) > 0.999 && (length( tangent ) < 0.5 || max( tangent.x, max( tangent.y, tangent.z ) ) > 0.999 * length( tangent ));
			values.Color.xyz = v.ObjectOrigin;
			values.Box = lined ? abs( v.Position - v.ObjectOrigin ) : 0;
		}
		if ( Foliage ) values.Height = v.ObjectPosition.z / 39.37;
		if ( PocketWorld )
		{
			float warp = Undecoded( PocketWarp.SampleLevel( PocketWarpSampler, v.Uv + v.Time * 0.03, 0 ), PocketWarpLinear ).r;
			float swell = lerp( 1, PocketWarpScale.y, values.Color.g ) * PocketWarpScale.x;
			v.Position.xy += (v.Position.xy - v.ObjectOrigin.xy) * swell * warp;
		}
	}

	static float4 Decoded( float4 texel, bool srgb ) { return srgb ? float4( SrgbGammaToLinear( texel.rgb ), texel.a ) : texel; }
	static float4 Undecoded( float4 texel, bool linear ) { return linear ? float4( SrgbLinearToGamma( texel.rgb ), texel.a ) : texel; }

	/// Shader Graph's contrast, about its midpoint
	static float Contrast( float x, float amount ) { return (x - 0.2176376) * amount + 0.2176376; }

	/// A texture projected along Unity's three axes (p in metres), blended by how much the normal faces each
	float4 Triplanar( SurfaceInput<Varyings> i, MaterialTexture2D tex, float3 p, float3 blend )
	{
		return i.Sample( tex, p.zy ) * blend.x + i.Sample( tex, p.xz ) * blend.y + i.Sample( tex, p.xy ) * blend.z;
	}

	// Shader Graph's triplanar normal, of p and n in Unity's space, as a normal in the surface's tangent space at a strength
	float3 TriplanarNormal( SurfaceInput<Varyings> i, MaterialTexture2D tex, bool srgb, float3 p, float3 n, float3 blend, float strength )
	{
		float3 x = UnpackNormal( Decoded( i.Sample( tex, p.zy ), srgb ) );
		float3 y = UnpackNormal( Decoded( i.Sample( tex, p.xz ), srgb ) );
		float3 z = UnpackNormal( Decoded( i.Sample( tex, p.xy ), srgb ) );
		x = float3( x.xy + n.zy, abs( x.z ) * n.x );
		y = float3( y.xy + n.xz, abs( y.z ) * n.y );
		z = float3( z.xy + n.xy, abs( z.z ) * n.z );
		float3 world = normalize( x.zyx * blend.x + y.xzy * blend.y + z * blend.z );
		world = float3( world.z, -world.x, world.y );
		float3 local = normalize( float3( dot( world, i.TangentU ), dot( world, i.TangentV ), dot( world, i.Normal ) ) );
		return float3( local.xy * strength, 1 + saturate( strength ) * (local.z - 1) );
	}

	float3 SampleNormal( SurfaceInput<Varyings> i, float2 uv )
	{
		return UnpackNormal( Decoded( i.Sample( Normal, uv ), NormalSrgb ) );
	}

	static float3 UnpackNormal( float4 packed )
	{
		return ComputeNormalFromRGTexture( float2( packed.r * packed.a, packed.g ) );
	}

	/// How much of a layer shows: its channel times the height, ramped between two edges. The height sits mostly between
	/// them, so even a full channel shows in patches.
	static float LayerWeight( float channel, float height, float2 edges )
	{
		return smoothstep( edges.x, edges.y, channel * height );
	}

	/// A layer's bumps added to a normal: its slope by its strength and weight, its depth scaled in.
	static float3 AddBumps( float3 normal, float3 layer, float strength, float weight )
	{
		return normalize( float3( normal.xy + layer.xy * strength * weight, normal.z * (1 + weight * saturate( strength ) * (layer.z - 1)) ) );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv * TexCoordTransform.xy + TexCoordTransform.zw;
		float2 glowUv = uv;
		float3 strength = float3( NormalStrength, NormalStrength, 1 );
		float4 color;
		float3 projectedNormal = 0;
		float2 projectedMask = 0;
		o.Metalness = Unlit ? 0 : Metalness;
		o.Roughness = Roughness;
		if ( UseGlossMap )
		{
			float4 gloss = Decoded( i.Sample( GlossMap, uv ), GlossMapSrgb );
			o.Metalness *= gloss.r;
			o.Roughness = 1 - (1 - Roughness) * gloss.a;
		}
		if ( OcclusionStrength != 0 )
			o.AmbientOcclusion = lerp( 1.0, Decoded( i.Sample( OcclusionMap, uv ), OcclusionMapSrgb ).g, OcclusionStrength );
		if ( DepthFog )
		{
			// Behind by view depth, as Unity measures it. Where the draw has no scene depth (ScenePosition comes back in
			// front of the surface, at the camera), the scene is taken as where the view leaves the pit's box, or as
			// bottomless under a pit thinner than a metre or turned from the world's axes.
			float3 middle = i.Varyings.Color.xyz;
			float3 box = i.Varyings.Box;
			float3 far = i.ScenePosition;
			float behind = dot( far - i.Position, i.CameraDirection ) / 39.37;
			if ( behind <= 0 )
			{
				float3 ray = -i.View;
				float3 way = step( 0, ray ) * 2 - 1;
				float3 exits = (way * box - (i.Position - middle)) / (way * max( abs( ray ), 1e-5 ));
				far = i.Position + ray * min( exits.x, min( exits.y, exits.z ) );
				behind = min( box.x, min( box.y, box.z ) ) > 19.685 ? dot( far - i.Position, i.CameraDirection ) / 39.37 : 1e6;
			}
			// The cube's is measured down from its middle, in widths of the cube across the face
			if ( DepthFogCube )
			{
				float reach = dot( i.Position - middle, i.Normal );
				behind = -dot( far - middle, i.Normal ) / (2 * reach);
			}
			float depth = dot( i.Position - i.Camera, i.CameraDirection ) / 39.37;
			float fog = pow( saturate( behind * DepthFogScale ), DepthFogPower );
			if ( DepthFogFade.y > DepthFogFade.x ) fog *= saturate( (depth - DepthFogFade.x) / (DepthFogFade.y - DepthFogFade.x) );
			float fading = DepthFogDistance.y > 0 ? saturate( (distance( i.Position, i.Camera ) / 39.37 - DepthFogDistance.x) / DepthFogDistance.y ) : 0;
			color = float4( MainColor.rgb * (1 - fading), fog );
		}
		else if ( LightShaft )
		{
			// Where the draw has no scene depth, it's taken as the full 5 m behind
			float behind = dot( i.ScenePosition - i.Position, i.CameraDirection ) / 39.37;
			if ( behind <= 0 ) behind = 5;
			float facing = 1 - min( pow( 1 - saturate( dot( i.Normal, i.View ) ), ShaftFresnel ) * 1.328125, 1 );
			float noise = Decoded( i.Sample( ShaftNoise, i.Uv * float2( 0.65, 3 ) + float2( i.Time * ShaftSpeed, 0 ) ), ShaftNoiseSrgb ).r * 0.7 + 0.3;
			float away = saturate( (saturate( (distance( i.Varyings.Color.xyz, i.Camera ) / 39.37 - ShaftNear) * 0.1 ) - 0.0617685) * 2.328809 );
			color = float4( 0, 0, 0, facing * noise * ShaftIntensity * min( behind, 5 ) / ShaftDepth * away );
		}
		else if ( Water )
		{
			// Ripples move over the world rather than the mesh, and sunlight from above shows from below.
			float2 world = i.Position.xy / 39.37;
			float3 slope = SampleNormal( i, world * 0.5 + i.Time * 0.05 ) + SampleNormal( i, world.yx * 0.35 - i.Time * 0.04 );
			o.Normal = normalize( slope * strength * float3( 1, 1, (i.Normal.z < 0) == i.FrontFace ? -1 : 1 ) );
			float facing = saturate( dot( i.View, o.Normal ) );
			color = lerp( MainColor, DepthColor, facing );
			color.a = lerp( 0.95, 0.7, facing );
		}
		else
		{
			bool planks = WoodRandom && uv.x > 0 && uv.x < 1 && uv.y > 0.3275 && uv.y < 0.8725;
			if ( planks ) uv.x += i.Varyings.Color.r;
			if ( Parallax )
			{
				float h = Decoded( i.Sample( ParallaxHeight, i.Uv ), ParallaxHeightSrgb ).r * ParallaxOffset * 0.01 - ParallaxOffset * 0.005;
				float3 view = normalize( float3( dot( i.View, i.TangentU ), dot( i.View, i.TangentV ), dot( i.View, i.Normal ) ) );
				uv = i.Uv * ParallaxTile;
				float2 shifted = i.Uv + h * view.xy / (view.z + 0.42) + uv;
				glowUv = shifted + UnpackNormal( Decoded( i.Sample( Normal, i.Uv ), NormalSrgb ) ).xy * ParallaxDistortion;
				float3 pattern = Undecoded( i.Sample( ParallaxMap, glowUv * ParallaxMapTransform.xy + ParallaxMapTransform.zw ), ParallaxMapLinear ).rgb;
				color = Undecoded( i.Sample( Color, shifted ), ColorLinear );
				color.rgb = max( color.rgb, saturate( pattern * ParallaxGlow ) );
			}
			else if ( PocketWorld )
			{
				// Shader Graph's triplanar in Unity's world (metres, y up), blended sharply by how the surface faces each axis.
				// The colour tiles by its own scale; the mask and normal once a metre, the normals reoriented onto the surface.
				float3 p = float3( -i.Position.y, i.Position.z, i.Position.x ) / 39.37, n = float3( -i.Normal.y, i.Normal.z, i.Normal.x );
				float3 w = pow( abs( n ), 5.24 );
				w /= dot( w, 1 );
				float3 q = p * PocketTile;
				color = Undecoded( i.Sample( Color, q.zy ), ColorLinear ) * w.x + Undecoded( i.Sample( Color, q.xz ), ColorLinear ) * w.y
					+ Undecoded( i.Sample( Color, q.xy ), ColorLinear ) * w.z;
				projectedMask = Decoded( i.Sample( Mask, p.zy ), MaskSrgb ).ra * w.x + Decoded( i.Sample( Mask, p.xz ), MaskSrgb ).ra * w.y
					+ Decoded( i.Sample( Mask, p.xy ), MaskSrgb ).ra * w.z;
				float3 nx = SampleNormal( i, p.zy ), ny = SampleNormal( i, p.xz ), nz = SampleNormal( i, p.xy );
				nx = float3( nx.xy + n.zy, abs( nx.z ) * n.x );
				ny = float3( ny.xy + n.xz, abs( ny.z ) * n.y );
				nz = float3( nz.xy + n.xy, abs( nz.z ) * n.z );
				float3 u = normalize( nx.zyx * w.x + ny.xzy * w.y + nz * w.z );
				projectedNormal = float3( u.z, -u.x, u.y );
			}
			else color = Undecoded( i.Sample( Color, uv ), ColorLinear );
			float3 normal = NormalStrength != 0 ? SampleNormal( i, uv ) * strength : float3( 0, 0, 1 );
			float4 mask = HasMask ? Decoded( i.Sample( Mask, uv ), MaskSrgb ) : 0;
			float pileGlitter = 0;
			if ( SnowTriplanar )
			{
				float3 p = float3( -i.Position.y, i.Position.z, i.Position.x ) / 39.37;
				float3 n = normalize( float3( -i.Normal.y, i.Normal.z, i.Normal.x ) );
				float3 blend = abs( n ) / dot( abs( n ), 1 );
				color = Undecoded( Triplanar( i, Color, p, blend ), ColorLinear );
				normal = TriplanarNormal( i, Normal, NormalSrgb, p * 0.5, n, blend, NormalStrength );
				pileGlitter = saturate( (Decoded( Triplanar( i, SnowGlitter, p * 1.5, blend ), SnowGlitterSrgb ).g - 0.26) * 2.4375 + 0.22 );
			}
			if ( LobbyTiles )
			{
				float crack = i.Varyings.Color.r, paint = i.Varyings.Color.g;
				color = lerp( color, Undecoded( i.Sample( Layer1Color, uv ), Layer1ColorLinear ), crack );
				mask = lerp( mask, Decoded( i.Sample( Layer1Mask, uv ), Layer1MaskSrgb ), crack );
				normal = lerp( SampleNormal( i, uv ), UnpackNormal( Decoded( i.Sample( Layer1Normal, uv ), Layer1NormalSrgb ) ), crack );
				normal = float3( normal.xy * NormalStrength, 1 + saturate( NormalStrength ) * (normal.z - 1) );
				// Shader Graph's overlay of the blend map on the green, faded in over its first few percent and out over its last
				float blend = Decoded( i.Sample( LayerHeight, i.Uv * LobbyBlendTiling ), LayerHeightSrgb ).r;
				float overlay = lerp( 2 * blend * paint, 1 - 2 * (1 - paint) * (1 - blend), step( 0.5, paint ) );
				float edge = saturate( paint * 33.99119 );
				edge = (edge + saturate( (paint - 0.0294194) * 1.0625 ) * (1 - edge)) * (1 - saturate( (paint - 0.9705958) * 34.00872 ));
				float tint = lerp( paint, overlay, saturate( edge ) ) * saturate( (mask.b - 0.2176376) * PaintContrast + 0.2176376 );
				color.rgb = lerp( color.rgb, color.rgb * TintColor, tint );
			}
			if ( Layered && LayerGrunge )
			{
				float2 dx = i.UvDdx * TexCoordTransform.xy, dy = i.UvDdy * TexCoordTransform.xy;
				float height = Decoded( i.Sample( LayerHeight, uv ), LayerHeightSrgb ).r;
				float3 paint = i.Varyings.Color.rgb;
				float3 weights = float3(
					saturate( (saturate( paint.r * 1.339 ) - 0.9609 * (1 - saturate( (height - 0.00543) * 1.1918 )) - 0.2176) * 3 + 0.2176 ),
					max( saturate( paint.g ) - 0.9609 * (1 - saturate( (height - 0.0922) * 1.1016 )), 0 ),
					max( saturate( (paint.b - 0.02893) * 3.2528 ) - 0.9609 * saturate( (height - 0.4033) * 1.6757 ), 0 ) );
				normal = SampleNormal( i, uv );
				normal = normalize( float3( normal.xy * NormalStrength, 1 + saturate( NormalStrength ) * (normal.z - 1) ) );
				color.rgb *= 1 - 0.3 * weights.x;
				if ( weights.x > 0 ) normal = AddBumps( normal, UnpackNormal( Decoded( i.SampleGrad( Layer1Normal, uv, dx, dy ), Layer1NormalSrgb ) ), LayerNormalStrength.x, weights.x );
				if ( weights.y > 0 )
				{
					color.rgb = lerp( color.rgb, Undecoded( i.SampleGrad( Layer2Color, uv, dx, dy ), Layer2ColorLinear ).rgb, weights.y );
					normal = AddBumps( normal, UnpackNormal( Decoded( i.SampleGrad( Layer2Normal, uv, dx, dy ), Layer2NormalSrgb ) ), LayerNormalStrength.y, weights.y );
				}
				if ( weights.z > 0 )
				{
					color.rgb = lerp( color.rgb, Undecoded( i.SampleGrad( Layer3Color, uv, dx, dy ), Layer3ColorLinear ).rgb, weights.z );
					normal = AddBumps( normal, UnpackNormal( Decoded( i.SampleGrad( Layer3Normal, uv, dx, dy ), Layer3NormalSrgb ) ), LayerNormalStrength.z, weights.z );
				}
			}
			else if ( Layered )
			{
				// The layers read inside branches that differ by pixel, so with the gradients taken before them
				float2 dx = i.UvDdx * TexCoordTransform.xy, dy = i.UvDdy * TexCoordTransform.xy;
				float height = Decoded( i.Sample( LayerHeight, uv ), LayerHeightSrgb ).r;
				float3 weights = float3( LayerWeight( i.Varyings.Color.r, height, LayerEdges ), LayerWeight( i.Varyings.Color.g, height, LayerEdges ), LayerWeight( i.Varyings.Color.b, height, LayerEdges ) );
				if ( weights.x > 0 )
				{
					color = lerp( color, Undecoded( i.SampleGrad( Layer1Color, uv, dx, dy ), Layer1ColorLinear ), weights.x );
					normal = lerp( normal, UnpackNormal( Decoded( i.SampleGrad( Layer1Normal, uv, dx, dy ), Layer1NormalSrgb ) ) * float3( LayerNormalStrength.xx, 1 ), weights.x );
					mask = lerp( mask, Decoded( i.SampleGrad( Layer1Mask, uv, dx, dy ), Layer1MaskSrgb ), weights.x );
				}
				if ( weights.y > 0 )
				{
					color = lerp( color, Undecoded( i.SampleGrad( Layer2Color, uv, dx, dy ), Layer2ColorLinear ), weights.y );
					normal = lerp( normal, UnpackNormal( Decoded( i.SampleGrad( Layer2Normal, uv, dx, dy ), Layer2NormalSrgb ) ) * float3( LayerNormalStrength.yy, 1 ), weights.y );
					mask = lerp( mask, Decoded( i.SampleGrad( Layer2Mask, uv, dx, dy ), Layer2MaskSrgb ), weights.y );
				}
				if ( weights.z > 0 )
				{
					color = lerp( color, Undecoded( i.SampleGrad( Layer3Color, uv, dx, dy ), Layer3ColorLinear ), weights.z );
					normal = lerp( normal, UnpackNormal( Decoded( i.SampleGrad( Layer3Normal, uv, dx, dy ), Layer3NormalSrgb ) ) * float3( LayerNormalStrength.zz, 1 ), weights.z );
					mask = lerp( mask, Decoded( i.SampleGrad( Layer3Mask, uv, dx, dy ), Layer3MaskSrgb ), weights.z );
				}
			}
			if ( PocketRot )
			{
				float2 world = float2( -i.Position.y, i.Position.z ) / 39.37;
				float rot = saturate( PocketNoise.y * 2 * GradientNoise( (world + PocketNoise.z + i.Uv) * PocketNoise.x ) + i.Varyings.Color.g );
				float under = Undecoded( i.Sample( PocketBlend, i.Uv ), PocketBlendLinear ).r;
				float blend = under <= 0.5 ? 2 * under * rot : 1 - 2 * (1 - under) * (1 - rot);
				blend = (clamp( blend, PocketRange.x, PocketRange.y ) - 0.2176) * PocketRange.z + 0.2176;
				float3 pocket = Undecoded( i.Sample( PocketTexture, i.Uv * PocketTile ), PocketTextureLinear ).rgb;
				color.rgb = lerp( color.rgb * TintColor, pocket, blend );
			}
			if ( TintMasked )
			{
				color.rgb *= lerp( 1, TintColor, color.a );
				color.a = 1;
			}
			else if ( TintCable )
			{
				float2 sheath = saturate( (mask.b - float2( 0.0882, 0.3794 )) * float2( 3.4344, 1.6114 ) );
				color.rgb = lerp( color.rgb, color.rgb * i.Varyings.Color.rgb, sheath.x + sheath.y * (1 - sheath.x) );
				color.rgb = lerp( color.rgb, TintColor, saturate( (mask.b - 0.6) * 2.5 ) );
			}
			else if ( TintPainted )
			{
				color.rgb = lerp( color.rgb, color.rgb * TintColor, mask.r * i.Varyings.Color.r );
			}
			else if ( Tinted )
			{
				// Shader Graph's overlay, in linear light, where the mask's blue is (white without one): a pale texture takes a
				// strong tint (road lines on white paint are yellow).
				float3 base = saturate( color.rgb );
				float3 overlay = TintMultiply ? color.rgb * TintColor : lerp( 2 * base * TintColor, 1 - 2 * (1 - base) * (1 - TintColor), step( 0.5, base ) );
				color.rgb = lerp( color.rgb, overlay, (HasMask ? mask.b : 1) * TintOpacity );
			}
			if ( planks )
			{
				// Half of Shader Graph's overlay of the stain
				float3 base = saturate( color.rgb ), stain = WoodStain( i.Varyings.Color.r );
				color.rgb = lerp( base, lerp( 2 * base * stain, 1 - 2 * (1 - base) * (1 - stain), step( 0.5, base ) ), 0.5 );
			}
			float snow = 0;
			if ( Snowy )
			{
				// In Unity's space: y up, metres
				float3 p = float3( -i.Position.y, i.Position.z, i.Position.x ) / 39.37;
				float3 n = normalize( float3( -i.Normal.y, i.Normal.z, i.Normal.x ) );
				float3 blend = abs( n ) / dot( abs( n ), 1 );
				float painted = i.Varyings.Color.r;
				float high = smoothstep( SnowHeightRamp.x, SnowHeightRamp.y, Contrast( Decoded( i.Sample( SnowHeight, i.Uv ), SnowHeightSrgb ).r, SnowHeightContrast ) );
				if ( SnowByVertexColor ) high = saturate( high * painted );
				// Grime overlaid with paint blotches, and a noise, eat into the snow on what doesn't face straight up
				float2 grime = Decoded( Triplanar( i, SnowGrunge, p * 0.3, blend ), SnowGrungeSrgb ).rg;
				float2 paint = Decoded( Triplanar( i, SnowPaint, p * 0.5, blend ), SnowPaintSrgb ).rg;
				float2 overlay = lerp( 2 * grime * paint, 1 - 2 * (1 - grime) * (1 - paint), step( 0.5, grime ) );
				grime = lerp( grime, overlay, 0.6 );
				float eaten = grime.y - Contrast( Decoded( Triplanar( i, SnowNoise, p * SnowNoiseScale, blend ), SnowNoiseSrgb ).g, 1.2 );
				float facing = saturate( smoothstep( SnowFacing.x, SnowFacing.y, n.y - (1 - n.y) * eaten ) - grime.x );
				facing = lerp( saturate( (facing - 0.244495) * 4.009974 ) * 0.605241, 1, saturate( (facing - 0.493828) * 1.994977 ) );
				if ( SnowByVertexColor )
					facing *= max( Contrast( Decoded( Triplanar( i, SnowNoise, p, blend ), SnowNoiseSrgb ).r, 1.2 ) * painted, Contrast( painted, 2 ) );
				snow = saturate( high * facing * SnowAmount );

				// Its normal, projected the same way
				float3 local = TriplanarNormal( i, SnowNormal, SnowNormalSrgb, p * 0.5, n, blend, SnowNormalStrength );
				color.rgb = lerp( color.rgb, Undecoded( Triplanar( i, SnowColor, p * 0.5, blend ), SnowColorLinear ).rgb, snow );
				normal = lerp( normal, local, snow );
			}
			color *= MainColor;
			if ( Unlit ) color *= i.Varyings.Color;
			if ( NormalStrength != 0 || Layered || Snowy || LobbyTiles || SnowTriplanar ) o.Normal = i.ToWorld( normalize( normal ) );
			if ( HasMask && !Unlit )
			{
				o.Metalness = lerp( MaskRemap.x, MaskRemap.y, mask.r );
				o.AmbientOcclusion = lerp( OcclusionRemap.x, OcclusionRemap.y, mask.g );
				o.Roughness = 1 - lerp( MaskRemap.z, MaskRemap.w, mask.a );
			}
			if ( SnowTriplanar )
			{
				o.Roughness = 1 - pileGlitter;
				o.Metalness = pileGlitter;
			}
			if ( Snowy )
			{
				// Where it's snowed, the glitter mask scales the smoothness, and makes it that metallic
				float smooth = 1 - o.Roughness;
				float glitter = (Decoded( i.Sample( SnowGlitter, uv * 3 ), SnowGlitterSrgb ).r - 0.2) * 6.142857 + 0.14;
				o.Roughness = 1 - saturate( lerp( smooth, smooth * glitter, snow ) );
				o.Metalness = saturate( snow * smooth * glitter );
			}
			if ( Foliage )
			{
				// The high definition pipeline's thin-object transmittance (Disney's, through the profile)
				float thickness = HasThickness ? i.Sample( Thickness, uv ).r : HasMask ? mask.b : 1;
				if ( FoliageByHeight ) thickness *= saturate( (i.Varyings.Height - FoliageHeight.x) / clamp( FoliageHeight.y, 0.1, 1 ) );
				float3 depth = FoliageShape * thickness;
				o.Transmission = 0.25 * (exp( -depth ) + 3 * exp( -depth / 3 ));
			}
			if ( TintCable && HasMask && !Unlit ) o.Roughness = 1 - saturate( (mask.a * 0.9 - 0.2176) * PaintContrast + 0.2176 );
			if ( TintPainted && HasMask && !Unlit )
			{
				float paint = mask.r * i.Varyings.Color.r;
				float bare = mask.a * saturate( (mask.a * 0.9 - 0.2176) * PaintContrast + 0.2176 );
				o.Metalness = 1 - paint;
				o.Roughness = 1 - lerp( bare, mask.a, paint );
			}
			if ( HasRoughnessMap ) o.Roughness = Decoded( i.Sample( RoughnessMap, uv ), RoughnessMapSrgb ).r;
			if ( HasMetalnessMap && !Unlit ) o.Metalness = Decoded( i.Sample( MetalnessMap, uv ), MetalnessMapSrgb ).r;
			if ( PocketWorld )
			{
				o.Normal = projectedNormal;
				o.Metalness = projectedMask.x;
				o.Roughness = 1 - projectedMask.y * PocketSmoothness;
			}
		}

		// Tyre tracks fade out by their vertex colour: red all of them, green to a tenth, through a smoothstep
		if ( OpacityRamped ) color.a *= i.Varyings.Color.r * (0.1 + 0.9 * smoothstep( OpacityRamp.x, OpacityRamp.y, 1 - i.Varyings.Color.g ));
		o.Albedo = color.rgb * i.VertexTint.rgb;
		o.Opacity = i.VertexTint.a * (AlphaTest || Translucent || Additive ? color.a : 1);
		// Unity's additive blending scales what's added by its alpha, which is how a material at zero alpha disappears.
		if ( Additive || Premultiplied ) o.Albedo *= o.Opacity;
		o.AlphaTestReference = AlphaTestReference;
		// Unity's occlusion only darkens indirect light.
		o.AmbientOcclusionDirectSpecular = 0;
		float3 emission = Pulse ? lerp( EmissionColor, PulseColor, sin( i.Time * PulseFrequency * 6.2831853 ) * 0.5 + 0.5 ) : EmissionColor;
		o.Emission = Undecoded( i.Sample( Emission, glowUv ), EmissionLinear ).rgb * emission;
		if ( CassieButton )
		{
			o.Albedo = 0;
			o.Emission = CassieGlow( (i.Varyings.Color.r + sin( i.Time ) + 1) * 0.5 ) * EmissionColor;
		}
		if ( CassieStrip )
		{
			// The wave rises to twice white at its middle and falls back, cubed out of Oklab
			float lit = fmod( floor( i.Uv.y ), StripWave.w ) == 0 ? 1 : 0;
			float along = fmod( (i.Time * StripWave.y + i.Uv.y) * StripWave.x, StripWave.z ) / StripWave.z;
			float wave = pow( saturate( along * 2.04816 ) * 1.25992 * (1 - saturate( (along - 0.48824) * 1.95405 )), 3 );
			o.Emission = Undecoded( i.Sample( Emission, i.Uv ), EmissionLinear ).r * lit * smoothstep( StripSmooth.x, StripSmooth.y, wave ) * EmissionColor;
			o.Opacity *= lit;
		}
		if ( NukePanel )
		{
			float t = i.Time * FlickerSpeed;
			float3 groups = Decoded( i.Sample( FlickerMask, uv ), FlickerMaskSrgb ).rgb;
			o.Emission *= dot( groups, float3( Flicker( SimpleNoise( t, 5 ) ), Flicker( SimpleNoise( t + 82, 3 ) ), Flicker( SimpleNoise( t + 28, 4 ) ) ) );
		}
		o.Unlit = Unlit;
		o.Additive = Additive;
	}

	/// Leaves let each light through from behind, by their colour and how much gets through them.
	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		if ( !Foliage ) return 0;
		float behind = saturate( dot( -o.Normal, light.Direction ) );
		return o.Albedo * o.Transmission * behind * light.Color * light.Attenuation * light.Visibility;
	}
}
