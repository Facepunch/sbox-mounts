using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using static SourceEngine2.Base.ParticleData;
using KV = System.Collections.Generic.Dictionary<string, object>;
namespace SourceEngine2.Formats;

internal sealed record ParticleLayer
{
	public string Texture { get; init; }
	public int Sequence { get; init; }
	public string[] Frames { get; init; }
	public bool Additive { get; init; }
	public float Overbright { get; init; } = 1;
	public int Count { get; init; }
	public float Rate { get; init; }
	public float Delay { get; init; }
	public float Duration { get; init; }
	public int Limit { get; init; }
	public Vector2 Life { get; init; }
	public Vector2 Radius { get; init; }
	public float StartScale { get; init; } = 1;
	public float EndScale { get; init; } = 1;
	public float Spread { get; init; }
	public Vector2 Speed { get; init; }
	public Vector3 Offset { get; init; }
	public float? Ground { get; init; }
	public float Feather { get; init; }
	public Vector3 Gravity { get; init; }
	public float Lift { get; init; }
	public Vector2? Roll { get; init; }
	public Vector3 Velocity { get; init; }
	public float Damping { get; init; }
	public Color ColorA { get; init; }
	public Color ColorB { get; init; }
	public float Alpha { get; init; } = 1;
	public bool Lit { get; init; }
	public float GradientBlend { get; init; } = 1;
	public float FadeIn { get; init; }
	public float FadeOut { get; init; }
	public (float At, Color Color)[] Gradient { get; init; }
}

internal static class CompiledParticle
{
	private static readonly string[] Skipped = ["_fallback", "_cheap", "decal", "distort", "collision_check", "flash_ana"];

	public static List<ParticleLayer> Read( Func<string, KV> load, string path )
	{
		var layers = new List<ParticleLayer>();
		Add( layers, load, path, 0, [] );
		return layers;
	}

	private static void Add( List<ParticleLayer> layers, Func<string, KV> load, string path, float delay, HashSet<string> visited )
	{
		if ( !visited.Add( path ) || load( $"{path}_c" ) is not { } system )
			return;

		if ( Layer( system, delay ) is { } layer )
			layers.Add( layer );

		foreach ( var child in system.Entries( "m_Children" ) )
		{
			var name = child.Text( "m_ChildRef" );
			if ( name is null || child.Flag( "m_bEndCap" ) || child.Flag( "m_bDisableChild" ) || Skipped.Any( name.Contains ) )
				continue;

			Add( layers, load, name, delay + child.Number( "m_flDelay" ), visited );
		}
	}

	private static ParticleLayer Layer( KV system, float delay )
	{
		var renderer = Enabled( system, "m_Renderers" )
			.Where( x => x.Text( "_class" ) is "C_OP_RenderSprites" or "C_OP_RenderTrails" )
			.OrderBy( x => x.Flag( "m_bOnlyRenderInEffectsBloomPass" ) )
			.FirstOrDefault();
		var texture = renderer?.Entries( "m_vecTexturesInput" ).FirstOrDefault()?.Text( "m_hTexture" );
		if ( texture is null )
			return null;

		var limit = (int)system.Index( "m_nMaxParticles", 1000 );
		var life = new Vector2( system.Number( "m_flConstantLifespan", 1 ) );
		var radius = new Vector2( system.Number( "m_flConstantRadius", 5 ) );
		var color = Tone( system.Items( "m_ConstantColor" ), Color.White );
		var ramp = renderer.Entries( "m_vecTexturesInput" )
			.FirstOrDefault( x => x.Text( "m_nTextureType" ) == "SPRITECARD_TEXTURE_1D_COLOR_LOOKUP" );
		var layer = new ParticleLayer
		{
			Texture = texture,
			Additive = renderer.Text( "m_nOutputBlendMode" ) == "PARTICLE_OUTPUT_BLEND_MODE_ADD",
			Overbright = Range( renderer, "m_flOverbrightFactor" )?.y ?? 1,
			Limit = limit,
			Feather = Range( renderer, "m_flFeatheringMaxDist" )?.y ?? 0,
			ColorA = color,
			ColorB = color,
			Alpha = color.a,
			Lit = ramp is null && !renderer.ContainsKey( "m_flSelfIllumAmount" ) && renderer.Text( "m_nOutputBlendMode" ) != "PARTICLE_OUTPUT_BLEND_MODE_ADD",
			GradientBlend = ramp is null ? 1 : Range( ramp, "m_flTextureBlend" )?.x ?? 1,
			Gradient = ramp?
				.Input( "m_Gradient" )?.Entries( "m_Stops" )
				.Select( x => (x.Number( "m_flPosition" ), Tone( x.Items( "m_Color" ), Color.White )) )
				.ToArray()
		};

		foreach ( var emitter in Enabled( system, "m_Emitters" ) )
		{
			var start = delay + (Range( emitter, "m_flStartTime" )?.x ?? 0);
			if ( emitter.Text( "_class" ) == "C_OP_InstantaneousEmitter" )
				layer = layer with { Count = layer.Count + (int)(Range( emitter, "m_nParticlesToEmit" )?.y ?? 1), Delay = start };
			else if ( emitter.Text( "_class" ) is "C_OP_ContinuousEmitter" or "C_OP_MaintainEmitter" )
				layer = layer with { Rate = layer.Rate + Middle( Range( emitter, "m_flEmitRate" ), 10 ), Delay = start, Duration = Range( emitter, "m_flEmissionDuration" )?.x ?? 0 };
		}
		if ( layer.Count == 0 && layer.Rate <= 0 )
			return null;

		foreach ( var init in Enabled( system, "m_Initializers" ) )
		{
			switch ( init.Text( "_class" ) )
			{
				case "C_INIT_InitFloat" when Range( init, "m_InputValue" ) is { } value && init.Text( "m_nSetMethod" ) is null or "PARTICLE_SET_REPLACE_VALUE":
					var field = init.Index( "m_nOutputField", 3 );
					if ( field == 1 )
						life = value;
					else if ( field == 3 )
						radius = value;
					else if ( field == 4 )
						layer = layer with { Roll = value };
					else if ( field == 7 )
						layer = layer with { Alpha = (value.x + value.y) / 2 };
					break;
				case "C_INIT_RandomColor":
					layer = layer with { ColorA = Tone( init.Items( "m_ColorMin" ), color ), ColorB = Tone( init.Items( "m_ColorMax" ), color ) };
					break;
				case "C_INIT_RandomSequence":
					layer = layer with { Sequence = (int)init.Index( "m_nSequenceMin" ) };
					break;
				case "C_INIT_CreateWithinSphereTransform":
					layer = layer with
					{
						Spread = Range( init, "m_fRadiusMax" )?.y ?? layer.Spread,
						Speed = new( Range( init, "m_fSpeedMin" )?.x ?? layer.Speed.x, Range( init, "m_fSpeedMax" )?.y ?? layer.Speed.y ),
						Velocity = layer.Velocity + Middle( init, "m_LocalCoordinateSystemSpeedMin", "m_LocalCoordinateSystemSpeedMax" )
					};
					break;
				case "C_INIT_VelocityRandom":
					layer = layer with { Speed = new( Range( init, "m_fSpeedMin" )?.x ?? 0, Range( init, "m_fSpeedMax" )?.y ?? 0 ) };
					break;
				case "C_INIT_PositionPlaceOnGround":
					layer = layer with { Ground = Range( init, "m_flOffset" )?.x ?? 0, Offset = layer.Offset.WithZ( 0 ) };
					break;
				case "C_INIT_PositionOffset":
					layer = layer with { Offset = layer.Offset + Middle( init, "m_OffsetMin", "m_OffsetMax" ) };
					break;
			}
		}

		foreach ( var op in Enabled( system, "m_Operators" ) )
		{
			switch ( op.Text( "_class" ) )
			{
				case "C_OP_BasicMovement":
					var drag = Range( op, "m_fDrag" )?.x ?? 0;
					layer = layer with { Gravity = Vector( op.GetValueOrDefault( "m_Gravity" ) ), Damping = drag > 0 ? -MathF.Log( 1 - MathF.Min( drag, 0.95f ) ) * 30 : 0 };
					break;
				case "C_OP_PerParticleForce" when op.Input( "m_vForce" )?.Input( "m_FloatComponentZ" ) is { } lift && lift.Text( "m_nType" ) == "PF_TYPE_PARTICLE_FLOAT":
					layer = layer with { Lift = lift.Number( "m_flMultFactor" ) };
					break;
				case "C_OP_InterpolateRadius":
					layer = layer with { StartScale = op.Number( "m_flStartScale", 1 ), EndScale = op.Number( "m_flEndScale", 1 ) };
					break;
				case "C_OP_FadeIn":
					layer = layer with { FadeIn = Fraction( op, "m_flFadeInTimeMax", 0.25f, life ) };
					break;
				case "C_OP_FadeOut":
					layer = layer with { FadeOut = Fraction( op, "m_flFadeOutTimeMax", 0.25f, life ) };
					break;
				case "C_OP_FadeOutSimple":
					layer = layer with { FadeOut = op.Number( "m_flFadeOutTime", 0.25f ) };
					break;
			}
		}

		return layer with { Life = life, Radius = radius };
	}

	private static float Fraction( KV op, string key, float fallback, Vector2 life )
		=> op.GetValueOrDefault( "m_bProportional" ) is false
			? op.Number( key, fallback ) / MathF.Max( (life.x + life.y) / 2, 0.001f )
			: op.Number( key, fallback );

	private static IEnumerable<KV> Enabled( KV system, string key )
		=> system.Entries( key ).Where( x => !x.Flag( "m_bDisableOperator" ) );

	private static float Middle( Vector2? range, float fallback )
		=> range is { } value ? (value.x + value.y) / 2 : fallback;

	private static Vector2? Range( KV values, string key )
	{
		var value = values.GetValueOrDefault( key );
		if ( value is not KV input )
			return value is null ? null : new Vector2( Convert.ToSingle( value ) );

		return input.Text( "m_nType" ) switch
		{
			"PF_TYPE_LITERAL" => new Vector2( input.Number( "m_flLiteralValue" ) ),
			"PF_TYPE_RANDOM_UNIFORM" or "PF_TYPE_RANDOM_BIASED" => new Vector2( input.Number( "m_flRandomMin" ), input.Number( "m_flRandomMax", 1 ) ),
			_ when input.Text( "m_nMapType" ) == "PF_MAP_TYPE_REMAP" => new Vector2( input.Number( "m_flOutput0" ), input.Number( "m_flOutput1", 1 ) ),
			_ => null
		};
	}

	private static Vector3 Middle( KV values, string min, string max )
		=> (Vector( values.GetValueOrDefault( min ) ) + Vector( values.GetValueOrDefault( max ) )) / 2;

	private static Vector3 Vector( object value )
	{
		if ( value is KV input )
		{
			if ( input.Text( "m_nType" ) == "PVEC_TYPE_FLOAT_COMPONENTS" )
				return new Vector3( Range( input, "m_FloatComponentX" )?.x ?? 0, Range( input, "m_FloatComponentY" )?.x ?? 0, Range( input, "m_FloatComponentZ" )?.x ?? 0 );

			value = input.GetValueOrDefault( "m_vLiteralValue" );
		}

		return value is object[] { Length: >= 3 } values && !values.Take( 3 ).Any( x => x is null or KV )
			? new Vector3( Convert.ToSingle( values[0] ), Convert.ToSingle( values[1] ), Convert.ToSingle( values[2] ) )
			: default;
	}

	private static Color Tone( object[] values, Color fallback )
	{
		if ( values.Length < 3 )
			return fallback;

		float Channel( int i ) => i < values.Length && values[i] is { } value ? Convert.ToSingle( value ) / 255 : 1;
		return new Color( Channel( 0 ), Channel( 1 ), Channel( 2 ), Channel( 3 ) );
	}
}
