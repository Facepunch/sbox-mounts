using Sandbox;
using SourceEngine2.Formats;
using System;
using System.Linq;
using System.Collections.Generic;
using KV = System.Collections.Generic.Dictionary<string, object>;
using static SourceEngine2.Base.ParticleData;

namespace SourceEngine2.Base;

sealed partial class ParticleConverter
{
	void ConfigureAppearance( ParticleEffect effect )
	{
		var renderer = renderers.FirstOrDefault();
		var color = data.Items( "m_ConstantColor" );
		effect.ApplyShape = true;
		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		effect.ApplyRotation = true;
		effect.Lifetime = data.Number( "m_flConstantLifespan", 1 );
		effect.InitialScale = data.Number( "m_flConstantRadius", 1 ) * 2;
		effect.Alpha = color.Length > 3 && color[3] is not null ? Convert.ToSingle( color[3] ) / 255 : 1;
		effect.Gradient = data.Tint( "m_ConstantColor", Color.White );
		effect.Brightness = renderer.Value( "m_flOverbrightFactor", 1 );
		var rgb = renderer.Vector( "m_vecColorScale", renderer.Vector( "m_ColorScale", Vector3.One * 255 ) / 255 );
		effect.Tint = new( rgb.x, rgb.y, rgb.z, renderer.Number( "m_flAlphaScale", 1 ) );
		effect.SheetSequence = renderer.Text( "_class" ) is "C_OP_RenderSprites" or "C_OP_RenderTrails";
		effect.SequenceId = data.Index( "m_nConstantSequenceNumber" );
		effect.SequenceSpeed = renderer.Text( "m_nAnimationType" ) == "ANIMATION_TYPE_MANUAL_FRAMES" ? 0 : renderer.Value( "m_flAnimationRate", 0.1f );
		effect.SequenceTime = 0;
		effect.SnapToFrame = !renderer.Flag( "m_bBlendFramesSeq0", true );
		effect.SequenceFitToLifetime = renderer.Text( "m_nAnimationType" ) == "ANIMATION_TYPE_FIT_LIFETIME";

		ConfigureInitialValues( effect );

		ParticleFloat? opacityScale = null;
		var secondaryAlpha = initializers.LastOrDefault( op => op.Text( "_class" ) == "C_INIT_InitFloat" && op.Index( "m_nOutputField" ) == 16 );
		if ( secondaryAlpha.Input( "m_InputValue" ).Text( "m_nType" ) is "PF_TYPE_LITERAL" or "PF_TYPE_RANDOM_UNIFORM" or "PF_TYPE_RANDOM_BIASED" )
			opacityScale = secondaryAlpha.Value( "m_InputValue", 1 );

		bool decay = false;
		foreach ( var op in operators )
		{
			switch ( op.Text( "_class" ) )
			{
				case "C_OP_Decay":
				case "C_OP_FadeAndKill":
				// Older effects can have lifetime fades without a separate decay operator.
				// An infinite lifetime would keep their normalized age at zero.
				case "C_OP_FadeOut":
				case "C_OP_FadeOutSimple":
					decay = true;
					break;
				case "C_OP_SetFloat" when op.Input( "m_InputValue" ).Text( "m_nType" ) == "PF_TYPE_PARTICLE_AGE_NORMALIZED":
					var value = op.Value( "m_InputValue" );
					switch ( op.Index( "m_nOutputField", 3 ) )
					{
						case 3:
							if ( op.Text( "m_nSetMethod" ) is null ) effect.InitialScale = 2;
							effect.Scale = value;
							break;
						case 4: effect.Roll = value; break;
						case 7 when op.Text( "m_nSetMethod" ) == "PARTICLE_SET_SCALE_INITIAL_VALUE":
						case 16: opacityScale = value; break;
						case 7: effect.Alpha = value; break;
						case 12: effect.Yaw = value; break;
						case 20: effect.Pitch = value; break;
						case 38: effect.SequenceTime = value; break;
					}
					break;
				case "C_OP_InterpolateRadius":
					var curve = Interpolate( op.Number( "m_flStartScale", 1 ), op.Number( "m_flEndScale", 1 ),
						op.Number( "m_flBias", 0.5f ), op.Flag( "m_bEaseInAndOut" ) );
					curve.TimeRange = new( op.Number( "m_flStartTime" ), op.Number( "m_flEndTime", 1 ) );
					effect.Scale = OverLife( curve );
					break;
				case "C_OP_ColorInterpolate":
					var fade = effect.GameObject.AddComponent<ParticleColorFade>();
					fade.Start = effect.Gradient;
					fade.End = op.Tint( "m_ColorFade", Color.White );
					fade.Interval = new( op.Number( "m_flFadeStartTime" ), op.Number( "m_flFadeEndTime", 1 ) );
					fade.Smooth = op.Flag( "m_bEaseInOut" );
					effect.ApplyColor = false;
					break;
				case "C_OP_Spin":
				case "C_OP_SpinYaw":
					var spin = Range( op.Number( "m_nSpinRateMinDegrees" ), op.Number( "m_nSpinRateDegrees" ) );
					SetSpin( effect, op.Text( "_class" ) == "C_OP_Spin" ? 4 : 12, spin );
					break;
			}
		}
		if ( !decay ) effect.Lifetime = float.MaxValue;
		ConfigureFades( effect, opacityScale );
		ConfigureByIndex( effect );
	}

	void ConfigureInitialValues( ParticleEffect effect )
	{
		foreach ( var op in initializers )
		{
			switch ( op.Text( "_class" ) )
			{
				case "C_INIT_RandomLifeTime":
					effect.Lifetime = RandomRange( op.Number( "m_fLifetimeMin", 1 ), op.Number( "m_fLifetimeMax", 1 ), op.Number( "m_fLifetimeRandExponent", 1 ) );
					break;
				case "C_INIT_RandomRadius":
					effect.InitialScale = RandomRange( op.Number( "m_flRadiusMin", 1 ) * 2, op.Number( "m_flRadiusMax", 1 ) * 2, op.Number( "m_flRadiusRandExponent", 1 ) );
					break;
				case "C_INIT_RandomAlpha":
					effect.Alpha = RandomRange( op.Number( "m_nAlphaMin", 255 ) / 255, op.Number( "m_nAlphaMax", 255 ) / 255, op.Number( "m_flAlphaRandExponent", 1 ) );
					break;
				case "C_INIT_RandomRotation":
				case "C_INIT_RandomYaw":
				case "C_INIT_RandomRotationSpeed":
					var spinning = op.Text( "_class" ) == "C_INIT_RandomRotationSpeed";
					var degrees = op.Number( "m_flDegrees" );
					var angle = RandomRange( degrees + op.Number( "m_flDegreesMin" ), degrees + op.Number( "m_flDegreesMax", 360 ),
						op.Number( "m_flRotationRandExponent", 1 ), op.Flag( "m_bRandomlyFlipDirection", spinning ) );
					var field = op.Index( "m_nFieldOutput", op.Text( "_class" ) == "C_INIT_RandomYaw" ? 12 : 4 );
					if ( spinning ) SetSpin( effect, field, angle );
					else SetInitialValue( effect, field, angle );
					break;
				case "C_INIT_RandomScalar":
					var attribute = op.Index( "m_nFieldOutput", 3 );
					var scale = attribute switch { 3 => 2, 5 => 180 / MathF.PI, _ => 1 };
					SetInitialValue( effect, attribute, RandomRange( op.Number( "m_flMin" ) * scale, op.Number( "m_flMax", 1 ) * scale, op.Number( "m_flExponent", 1 ) ) );
					break;
				case "C_INIT_InitVec":
					var vector = op.Input( "m_InputValue" );
					switch ( op.Index( "m_nOutputField", 6 ) )
					{
						case 6 when vector.Text( "m_nType" ) == "PVEC_TYPE_LITERAL_COLOR":
							effect.Gradient = vector.Tint( "m_LiteralColor", Color.White );
							break;
						case 2 when vector.Text( "m_nType" ) == "PVEC_TYPE_RANDOM_UNIFORM_OFFSET":
							effect.GameObject.AddComponent<ParticleLocalVelocity>().Velocity = Range( vector.Vector( "m_vRandomMin" ), vector.Vector( "m_vRandomMax" ) );
							break;
						case 21 when vector.Text( "m_nType" ) == "PVEC_TYPE_LITERAL":
							var normal = vector.Vector( "m_vLiteralValue" );
							if ( normal.IsNearlyZero() ) break;
							var angles = Rotation.LookAt( normal ).Angles();
							effect.InitialPitch = angles.pitch;
							effect.InitialYaw = angles.yaw;
							break;
					}
					break;
				case "C_INIT_InitFloat":
					SetInitialValue( effect, op );
					break;
				case "C_INIT_ColorLitPerParticle":
				case "C_INIT_RandomColor":
					effect.Gradient = new ParticleGradient
					{
						Type = ParticleGradient.ValueType.Range,
						Evaluation = ParticleGradient.EvaluationType.Particle,
						ConstantA = op.Tint( "m_ColorMin", Color.White ),
						ConstantB = op.Tint( "m_ColorMax", Color.White )
					};
					break;
				case "C_INIT_RandomSequence":
					effect.SequenceId = Sequence( op );
					break;
				case "C_INIT_RandomYawFlip":
					var chance = op.Number( "m_flPercent", 0.5f );
					effect.InitialYaw = chance <= 0 ? 0 : chance >= 1 ? 180 : new ParticleFloat
					{
						Type = ParticleFloat.ValueType.Curve,
						Evaluation = ParticleFloat.EvaluationType.Seed,
						CurveA = new Curve( new Curve.Frame( 0, 0 ) { Mode = Curve.HandleMode.Stepped }, new Curve.Frame( 1 - chance, 180 ) )
					};
					break;
			}
		}
	}

	void ConfigureByIndex( ParticleEffect effect )
	{
		foreach ( var op in initializers )
		{
			if ( op.Text( "_class" ) != "C_INIT_RemapParticleCountToScalar" ) continue;
			var field = op.Index( "m_nFieldOutput", 3 );
			if ( field is not (1 or 3 or 7 or 9 or 16) ) continue;

			var order = effect.GameObject.AddComponent<ParticleByIndex>();
			order.Input = new( op.Index( "m_nInputMin" ), op.Index( "m_nInputMax", 10 ) );
			order.Wrap = op.Flag( "m_bWrap" );
			order.OnlyInRange = op.Flag( "m_bActiveRange" );
			order.Multiply = field == 16 || op.Flag( "m_bScaleInitialRange" ) || op.Text( "m_nSetMethod" ) == "PARTICLE_SET_SCALE_INITIAL_VALUE";
			var scale = field == 3 && !order.Multiply ? 2 : 1;
			order.Output = Interpolate( op.Number( "m_flOutputMin" ) * scale, op.Number( "m_flOutputMax", 1 ) * scale, op.Number( "m_flRemapBias", 0.5f ) );
			order.Channel = field switch
			{
				1 => ParticleByIndex.Target.Lifetime,
				3 => ParticleByIndex.Target.Size,
				9 => ParticleByIndex.Target.Sequence,
				_ => ParticleByIndex.Target.Opacity
			};
			if ( order.Channel != ParticleByIndex.Target.Opacity ) continue;
			order.Fade = effect.GameObject.GetComponent<ParticleFade>( true );
			effect.ApplyAlpha = false;
		}
	}

	static ParticleFloat Sequence( KV op )
	{
		if ( op.ContainsKey( "m_WeightedList" ) )
		{
			// A stepped curve maps one stable random sample to the weighted sprite sequence.
			var choices = op.Entries( "m_WeightedList" ).Where( v => v.Number( "m_flRelativeWeight", 1 ) > 0 ).ToArray();
			if ( choices.Length > 0 )
			{
				float total = choices.Sum( v => v.Number( "m_flRelativeWeight", 1 ) ), weight = 0;
				var frames = new List<Curve.Frame>( choices.Length );
				foreach ( var choice in choices )
				{
					frames.Add( new Curve.Frame( weight / total, choice.Index( "m_nSequence" ) ) { Mode = Curve.HandleMode.Stepped } );
					weight += choice.Number( "m_flRelativeWeight", 1 );
				}
				return new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Seed, CurveA = new Curve( frames ) };
			}
		}
		var min = op.Index( "m_nSequenceMin" );
		var max = op.Index( "m_nSequenceMax" );
		return max <= min ? min : new ParticleFloat( min, MathF.BitDecrement( max + 1f ) );
	}

	static void SetInitialValue( ParticleEffect effect, KV op )
	{
		var input = op.Input( "m_InputValue" );
		if ( input.Text( "m_nType" ) is not ("PF_TYPE_LITERAL" or "PF_TYPE_RANDOM_UNIFORM" or "PF_TYPE_RANDOM_BIASED" or "PF_TYPE_PARTICLE_DETAIL_LEVEL") ) return;
		var field = op.Index( "m_nOutputField", 3 );
		SetInitialValue( effect, field, op.Value( "m_InputValue", scale: field == 3 ? 2 : 1 ) );
	}

	static void SetSpin( ParticleEffect effect, int field, ParticleFloat speed )
	{
		var spin = effect.AngularVelocity;
		if ( field == 20 ) spin.X = speed;
		else if ( field == 12 ) spin.Y = speed;
		else spin.Z = speed;
		effect.AngularVelocity = spin;
	}

	static void SetInitialValue( ParticleEffect effect, int field, ParticleFloat value )
	{
		switch ( field )
		{
			case 1: effect.Lifetime = value; break;
			case 3: effect.InitialScale = value; break;
			case 4: effect.InitialRoll = value; break;
			case 5: SetSpin( effect, 4, value ); break;
			case 7: effect.Alpha = value; break;
			case 9: effect.SequenceId = value; break;
			case 12: effect.InitialYaw = value; break;
			case 20: effect.InitialPitch = value; break;
			case 38: effect.SequenceTime = value; break;
		}
	}

	void ConfigureFades( ParticleEffect effect, ParticleFloat? opacityScale )
	{
		var fadeIn = operators.LastOrDefault( op => op.Text( "_class" ) is "C_OP_FadeIn" or "C_OP_FadeInSimple" );
		var fadeOut = operators.LastOrDefault( op => op.Text( "_class" ) is "C_OP_FadeOut" or "C_OP_FadeOutSimple" );
		var kill = operators.LastOrDefault( op => op.Text( "_class" ) == "C_OP_FadeAndKill" );
		if ( fadeIn is null && fadeOut is null && kill is null && opacityScale is null ) return;
		var fade = effect.GameObject.AddComponent<ParticleFade>();
		fade.Opacity = effect.Alpha;
		fade.Scale = opacityScale ?? 1;
		effect.ApplyAlpha = false;
		if ( kill is not null )
		{
			fade.In = kill.Number( "m_flEndFadeInTime", 0.5f );
			fade.Out = 1 - kill.Number( "m_flStartFadeOutTime", 0.5f );
			fade.StartAlpha = kill.Number( "m_flStartAlpha" );
			fade.EndAlpha = kill.Number( "m_flEndAlpha" );
		}
		if ( fadeIn is not null )
		{
			fade.In = fadeIn.Text( "_class" ) == "C_OP_FadeInSimple" ? fadeIn.Number( "m_flFadeInTime", 0.25f ) :
				Range( fadeIn.Number( "m_flFadeInTimeMin", 0.25f ), fadeIn.Number( "m_flFadeInTimeMax", 0.25f ) );
			fade.RelativeIn = fadeIn.Flag( "m_bProportional", true );
		}
		if ( fadeOut is not null )
		{
			fade.Out = fadeOut.Text( "_class" ) == "C_OP_FadeOutSimple" ? fadeOut.Number( "m_flFadeOutTime", 0.25f ) :
				Range( fadeOut.Number( "m_flFadeOutTimeMin", 0.25f ), fadeOut.Number( "m_flFadeOutTimeMax", 0.25f ) );
			fade.RelativeOut = fadeOut.Flag( "m_bProportional", true );
			fade.SmoothOut = fadeOut.Flag( "m_bEaseInAndOut", true );
			fade.Bias = fadeOut.Number( "m_flFadeBias", 0.5f );
		}
	}
}
