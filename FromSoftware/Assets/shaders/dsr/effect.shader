import sbox.surface.v1;

public struct EffectVaryings
{
	public float4 Color : COLOR0;
	public float4 Place : TEXCOORD0;                                      // where on the picture, how bright it is, and over what distance it fades out before what is behind it
	public float4 Drift : TEXCOORD1;                                      // how far two layers of noise have moved
}

/// What DsrFxDrawer says about something in the air. Each has six of these, all the same, for the corners of its picture.
/// In a trail they are its own corners, and in a model those of the model.
public struct EffectVertex
{
	public float3 Position : POSITION;
	public float3 Velocity : NORMAL;                                       // in a trail: which way it went, and nothing for a blade
	public float4 Turn : TANGENT;                                          // the rotation of what let it loose
	public float4 Color : COLOR0;                                          // only in models
	public float4 Times : TEXCOORD0;                                       // when it began, its number, how long it lives, when what let it loose began
	public float4 Step : TEXCOORD1;                                        // when it was where it is said to be, and in a trail which side of it this is
}

/// Particles of the game's effects: pictures that shine by themselves, and haze that bends what is behind it. Their
/// brightness is that on the screen, however bright the map is.
[TwoSided, NoDepthWrite]
public struct DsrEffect : ISurface
{
	typealias Varyings = EffectVaryings;
	typealias VertexInput = EffectVertex;

	float Kind = 0;                                                        // 0 a picture, 1 a drop, 2 a line, 3 a trail, 4 a model
	float Facing = 1;                                                      // as in the files: 0 on the ground, 1 to the camera, 2 its own way, 4 upright
	float Glow = 0;
	float Covers = 0;
	float Steam = 0;                                                       // for clouds without color: how bright fires are, which these are not
	float Nearer = 0;
	float Mist = 0;
	float Gamma = 1;
	float Spins = 0;
	float4 Spans = float4( 1, 0, 1, 0 );                                   // over how many seconds the curves go and whether they repeat, for itself and for what let it loose
	float4 Sheet = float4( 1, 1, 0, 0 );                                   // columns and pictures, and the first of them: least and range

	// Curves over time: color, tint, size with brightness and picture, turn, drift. And what each is multiplied with
	[Srgb( false )] Texture2D Curves;
	float4 ColorScale = 1;
	float4 ColorLeast = 1;
	float4 ColorRange = 0;
	float4 TintScale = 1;
	float4 SizeScale = 1;
	float4 SizeChance = float4( 1, 0, 1, 0 );                              // width: least and range, height: least and range
	float4 SpinScale = 0;
	float4 SpinPace = 0;                                                   // for what turns at the same pace all the time
	float4 SpinLeast = 1;
	float4 SpinRange = 0;
	float4 TurnLeast = 0;
	float4 TurnRange = 0;
	float4 DriftScale = 0;
	float4 DriftPace = 0;
	float4 DriftLeast = 0;
	float4 DriftRange = 0;

	[Attribute( "DsrNow" )] float Now = 0;

	// For one model
	[Attribute( "DsrShapePlace" )] float4 ShapePlace = float4( 0, 0, 0, 1 );   // and how much nearer it is drawn
	[Attribute( "DsrShapeTurn" )] float4 ShapeTurn = float4( 0, 0, 0, 1 );
	[Attribute( "DsrShapeScale" )] float4 ShapeScale = 1;                  // and how bright it is
	[Attribute( "DsrShapeTint" )] float4 ShapeTint = 1;

	static const int CurveSize = 64;
	static const float NearerShare = 1, NearerLeast = 20, StreakWidth = 0.42, StreakShade = 0.5, SteamFade = 1.5;

	float4 Curve( int row, float share, float repeats )
	{
		float x = ( repeats > 0 ? frac( share ) : saturate( share ) ) * ( CurveSize - 1 );
		int from = (int)x;
		return lerp( Curves.Load( int3( from, row, 0 ) ), Curves.Load( int3( min( from + 1, CurveSize - 1 ), row, 0 ) ), x - from );
	}

	/// The same for what can be below zero
	float4 SignedCurve( int row, float share, float repeats ) { return ( Curve( row, share, repeats ) * 255 - 128 ) / 127; }

	/// What chance makes of something, always the same for the same number, as in DsrFx.Pick
	static float Pick( int seed, int what )
	{
		uint x = uint( seed + what ) * 0x9E3779B1u;
		x = ( x ^ ( x >> 15 ) ) * 0x85EBCA77u;
		x = ( x ^ ( x >> 13 ) ) * 0xC2B2AE3Du;
		return float( ( x ^ ( x >> 16 ) ) & 0xFFFFFFu ) / 16777216.0;
	}

	static float3 Pick3( int seed, int what ) { return float3( Pick( seed, what ), Pick( seed, what + 1 ), Pick( seed, what + 2 ) ); }

	static float3 SafeNormal( float3 v )
	{
		float size = length( v );
		return size > 0.0001 ? v / size : float3( 0, 0, 1 );
	}

	static float3 Rotate( float4 turn, float3 v )
	{
		float3 t = 2 * cross( turn.xyz, v );
		return v + turn.w * t + cross( turn.xyz, t );
	}

	static float4 Around( float3 axis, float angle ) { return float4( axis * sin( angle / 2 ), cos( angle / 2 ) ); }
	static float4 Both( float4 a, float4 b ) { return float4( a.w * b.xyz + b.w * a.xyz + cross( a.xyz, b.xyz ), a.w * b.w - dot( a.xyz, b.xyz ) ); }

	public SurfaceVertex BuildVertex( VertexInput v, VertexStageInput s, out Varyings values )
	{
		SurfaceVertex o = {};
		values.Color = 0;
		values.Place = 0;
		values.Drift = 0;
		o.Position = v.Position;
		if ( Kind > 3.5 )
		{
			float3 at = ShapePlace.xyz + Rotate( ShapeTurn, v.Position * ShapeScale.xyz );
			o.Position = s.Camera + ( at - s.Camera ) * ShapePlace.w;
			values.Color = v.Color * ShapeTint;
			values.Place = float4( v.Times.xy, ShapeScale.w, 0 );
			return o;
		}

		int seed = (int)v.Times.y;
		float age = max( 0, Now - v.Times.x ), partAge = max( 0, Now - v.Times.w );
		if ( age >= v.Times.z ) return o;
		float share = age / Spans.x, repeats = Spans.y;
		float4 color = Curve( 0, share, repeats ) * ColorScale * ( ColorLeast + ColorRange * Pick( seed, 40 ) ) * Curve( 1, partAge / Spans.z, Spans.w ) * TintScale;
		float4 size = Curve( 2, share, repeats ) * SizeScale;
		if ( color.a <= 0.004 ) return o;
		color = float4( pow( saturate( color.rgb ), Gamma ), saturate( color.a ) );
		float boost = size.z;
		if ( Kind > 2.5 )
		{
			// Gone from where it was in no time, and only a hint of its way is left
			float along = age / v.Times.z;
			color.a *= ( 1 - along ) * ( 1 - along );
			if ( any( v.Velocity != 0 ) ) o.Position += SafeNormal( cross( v.Velocity, v.Position - s.Camera ) ) * ( size.x * ( v.Step.y - 0.5 ) );
			values.Color = color;
			values.Place = float4( clamp( along, 0.01, 0.99 ), v.Step.y, boost, 0 );
			return o;
		}

		if ( Steam > 0 && abs( color.r - color.b ) < 0.047 && abs( color.r - color.g ) < 0.047 )
		{
			boost /= Steam;
			color.a = pow( color.a, SteamFade );
		}

		float3 offset = v.Position + v.Velocity * max( 0, Now - v.Step.x ) - s.Camera;
		float away = length( offset );
		float width = size.x * ( SizeChance.x + SizeChance.y * Pick( seed, 41 ) ), height = size.y * ( SizeChance.z + SizeChance.w * Pick( seed, 42 ) );
		if ( Kind > 0.5 && Kind < 1.5 )
		{
			// Drops, which are as many times longer than they are wide. Those that cover what is behind them have no light of their own
			width *= StreakWidth;
			height = width * max( 1, size.y );
			if ( Covers > 0 ) color.rgb *= StreakShade;
		}
		if ( width <= 0.01 || away < 4 || dot( offset, s.CameraDirection ) < -60 ) return o;

		float3 right, up, turn = 0;
		if ( Spins > 0 ) turn = TurnLeast.xyz + TurnRange.xyz * Pick3( seed, 43 ) + ( SignedCurve( 3, share, repeats ).xyz * SpinScale.xyz + SpinPace.xyz * age ) * ( SpinLeast.xyz + SpinRange.xyz * Pick3( seed, 46 ) );
		if ( Kind > 0.5 )
		{
			// Drawn out along its way
			up = dot( v.Velocity, v.Velocity ) > 1 ? normalize( v.Velocity ) : Rotate( v.Turn, float3( 1, 0, 0 ) );
			right = SafeNormal( cross( up, offset ) );
		}
		else if ( Facing > 1.5 && Facing < 2.5 )
		{
			// The angles are around the axes of the game, as in DsrFxRun.Turned
			float4 plane = Both( v.Turn, Both( Both( Around( float3( 0, 0, 1 ), -turn.y ), Around( float3( 1, 0, 0 ), turn.z ) ), Around( float3( 0, -1, 0 ), turn.x ) ) );
			right = Rotate( plane, float3( 0, -1, 0 ) );
			up = Rotate( plane, float3( 0, 0, 1 ) );
		}
		else
		{
			float sine = sin( turn.z ), cosine = cos( turn.z );
			float3 across = SafeNormal( cross( s.CameraDirection, float3( 0, 0, 1 ) ) ), above = cross( across, s.CameraDirection );
			if ( Facing < 0.5 )
			{
				right = float3( cosine, sine, 0 );
				up = float3( -sine, cosine, 0 );
			}
			else if ( Facing > 3.5 )
			{
				// Sheets that stand in the fire and turn around, unless they are glows, which face the camera
				right = Glow > 0 || Spins == 0 || turn.z == 0 ? -SafeNormal( cross( float3( 0, 0, 1 ), offset ) ) : float3( cosine, sine, 0 );
				up = float3( 0, 0, 1 );
			}
			else
			{
				right = across * cosine + above * sine;
				up = above * cosine - across * sine;
			}
		}

		// Nearer than it is, but no larger on screen, or walls would cut it off
		float most = max( width, height ), nearer = min( min( max( Nearer, Glow > 0 ? most * 0.5 : 0 ), most * NearerShare + NearerLeast ), away * 0.5 );
		float closer = nearer > 0 ? 1 - nearer / away : Nearer < -1 ? 1 + min( -Nearer, most * NearerShare + NearerLeast ) / away : 1;

		// Something that fills the view when one walks through it fades out before, and mist is only seen from away
		if ( most > 30 ) color.a *= saturate( away / ( most * 0.6 ) );
		if ( Mist > 0 && most > 100 ) color.a *= saturate( ( away - most * 2.5 ) / ( most * 6.5 ) );
		float soft = Kind > 0.5 || most < 4 ? 0 : clamp( min( width, height ) * closer * 0.3, 2, 40 );
		if ( Haze ) boost *= min( 1, 250 / away );

		uint corner = s.VertexId % 6;
		float2 side = float2( corner == 0 || corner == 3 || corner == 5 ? -1 : 1, corner == 2 || corner == 4 || corner == 5 ? -1 : 1 );
		o.Position = s.Camera + ( offset + ( right * side.x * width + up * side.y * height ) / 2 ) * closer;

		float2 cell = float2( 1 / Sheet.x, 1 / max( 1, ceil( Sheet.y / Sheet.x ) ) ), first = 0;
		if ( Sheet.y > 1 )
		{
			float frame = floor( Sheet.z + Sheet.w * Pick( seed, 49 ) + size.w + 0.001 );
			frame -= floor( frame / Sheet.y ) * Sheet.y;
			first = float2( frame - floor( frame / Sheet.x ) * Sheet.x, floor( frame / Sheet.x ) );
		}
		values.Color = color;
		values.Place = float4( ( first + float2( side.x + 1, 1 - side.y ) / 2 ) * cell, boost, soft );
		values.Drift = DriftLeast + DriftRange * float4( Pick3( seed, 50 ), Pick( seed, 53 ) ) + SignedCurve( 4, share, repeats ) * DriftScale + DriftPace * age;
		return o;
	}

	[Feature, Blend( BlendMode.Alpha )] bool Translucent;
	[Feature, Blend( BlendMode.Additive )] bool AdditiveBlend;
	[Feature, Blend( BlendMode.Alpha )] bool Haze;
	[Feature, Blend( BlendMode.Multiply )] bool Subtract;                  // darkness, which takes light away

	// The view so far, from DsrFxDrawer, which draws haze after everything else
	[Attribute( "DsrBehind" )] Texture2D Behind;
	[Sampler( Filter.Trilinear, Address.Mirror )] SamplerState BehindFiltering;

	// Colors are mixed before they are made linear
	[Srgb( false )] Texture2D Color;
	[Srgb( false )] Texture2D Second;
	[Srgb( false )] Texture2D Third;
	float Layers = 0;

	// For the whole map, from the mount
	[Attribute( "DsrLit" )] float MapLit = 0;
	[Attribute( "DsrTone" )] float4 Tone = float4( 1, 1, 1, 0 );
	[Attribute( "DsrContrast" )] float3 Contrast = 1;
	[Attribute( "DsrBrightness" )] float3 Brightness = 1;
	[Attribute( "DsrMeter" )] float Meter = 0;

	/// The same curve as in lit.shader
	static float3 Filmic( float3 x )
	{
		return saturate( 1.25 * x * ( x + 0.3 ) / ( x * ( x + 1.65 ) + 1.3 ) );
	}

	/// How far away what is behind this pixel is, along its view ray. The engine's ScenePosition takes the depth buffer
	/// the wrong way around, which puts it right before the camera. The other way around is the larger of the two.
	static const float Endless = 1000000;
	static float DistanceBehind( SurfaceInput<Varyings> i )
	{
		// Where there is nothing at all behind it, that place has no direction, and may not even be a number
		float along = max( dot( normalize( i.Position - i.Camera ), i.CameraDirection ), 0.0001 );
		float away = length( i.ScenePosition - i.Camera );
		if ( !( away < Endless ) ) return Endless;
		float given = 1 / max( away * along, 0.0001 );
		float other = i.ProjectionToView[3].z + 2 * i.ProjectionToView[3].w - given;
		return 1 / ( max( min( given, other ), 0.000001 ) * along );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float4 vertex = i.Varyings.Color;
		float2 uv = i.Varyings.Place.xy;
		float4 color = i.Sample( Color, uv );
		if ( Layers > 0 ) color *= i.Sample( Second, uv + i.Varyings.Drift.xy );
		if ( Layers > 1 ) color *= i.Sample( Third, uv + i.Varyings.Drift.zw );

		o.Albedo = 0;
		o.Unlit = true;
		o.Fog = !AdditiveBlend && !Haze && !Subtract && MapLit == 0;
		o.Additive = AdditiveBlend;

		// Walls and ground do not cut it off, it gets thinner close to them
		float gap = DistanceBehind( i ) - length( i.Position - i.Camera );
		float soft = i.Varyings.Place.w > 0 ? saturate( gap / i.Varyings.Place.w ) : 1;

		if ( Haze )
		{
			// A picture of slopes, like a normal map, and one that says where it is seen
			float mask = i.Sample( Second, uv ).a;
			float2 slope = color.rg * 2 - 1;
			float strength = mask * vertex.a * soft;
			float4 projected = mul( i.WorldToProjection, float4( i.PositionFromOrigin, 0 ) );
			float2 screen = projected.xy / projected.w * 0.5 + 0.5;
			screen.y = 1 - screen.y;
			screen += slope * strength * i.Varyings.Place.z;
			o.Emission = Behind.SampleLevel( BehindFiltering, saturate( screen ), 0 ).rgb;
			o.Opacity = saturate( strength * 4 );
			return;
		}

		color.rgb *= vertex.rgb;
		o.Emission = pow( abs( color.rgb ), 2.2 ) * i.Varyings.Place.z;
		if ( MapLit > 0 ) o.Emission /= Tone.x;
		o.Opacity = saturate( color.a * vertex.a ) * soft;
		if ( !AdditiveBlend && !Subtract ) o.Opacity = OpacityInLight( o.Opacity, saturate( dot( color.rgb, float3( 0.2126, 0.7152, 0.0722 ) ) * i.Varyings.Place.z ) );
	}

	// The game mixes smoke with what is behind it as both look on screen, the engine as light. There, bright smoke would cover
	// dark ground about twice as much. What is behind counts as rather dark, which most of these maps are.
	static float OpacityInLight( float opacity, float bright )
	{
		const float Dark = 0.3;
		if ( bright < Dark + 0.05 ) return opacity;
		float from = pow( Dark, 2.2 );
		return ( pow( lerp( Dark, bright, opacity ), 2.2 ) - from ) / ( pow( bright, 2.2 ) - from );
	}

	public float3 Light( SurfaceOutput o, SurfaceInput<Varyings> i, LightSample light )
	{
		return 0;
	}

	public float4 Composite( float4 shaded, SurfaceOutput o, SurfaceInput<Varyings> i )
	{
		// What is behind haze has been through this already
		if ( Haze ) return float4( o.Emission, o.Opacity );
		if ( Subtract ) return Meter > 0 ? float4( 1, 1, 1, 1 ) : float4( SrgbGammaToLinear( saturate( 1 - pow( max( o.Emission * ( MapLit > 0 ? Tone.x : 1 ), 0 ), 1 / 2.2 ) * o.Opacity ) ), 1 );
		if ( MapLit == 0 ) return shaded;

		// Light does not count for how bright the view is, or fires would darken it
		if ( Meter > 0 ) return 0;
		float3 color = pow( Filmic( shaded.rgb * Tone.x ), 1 / 2.2 );
		color = ( color * Brightness - 0.5 ) * Contrast + 0.5;
		return float4( SrgbGammaToLinear( saturate( color ) ), shaded.a );
	}
}
