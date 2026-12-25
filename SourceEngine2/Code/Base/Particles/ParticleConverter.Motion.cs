using Sandbox;
using System;
using System.Linq;
using static SourceEngine2.Base.ParticleData;

namespace SourceEngine2.Base;

sealed partial class ParticleConverter
{
	void ConfigureInitializers( GameObject go, ParticleEffect effect )
	{
		// Components subscribe to ParticleCreated in reverse order on activation.
		// Preserve the authored order, e.g. resize and offset before projecting onto the ground.
		for ( int i = initializers.Length - 1; i >= 0; i-- )
		{
			var op = initializers[i];
			switch ( op.Text( "_class" ) )
			{
				case "C_INIT_CreationNoise" when op.Index( "m_nFieldOutput", 3 ) == 3:
					var size = go.AddComponent<ParticleSizeNoise>();
					size.Diameter = new( op.Number( "m_flOutputMin" ) * 2, op.Number( "m_flOutputMax", 1 ) * 2 );
					size.SpatialFrequency = op.Number( "m_flNoiseScaleLoc", 0.001f );
					size.TemporalFrequency = op.Number( "m_flNoiseScale", 0.1f );
					size.WorldFrequency = op.Number( "m_flWorldTimeScale" );
					size.Offset = op.Vector( "m_vecOffsetLoc" ) * size.SpatialFrequency + Vector3.One * (op.Number( "m_flOffset" ) * size.TemporalFrequency);
					break;
				case "C_INIT_InitFloat" when op.Index( "m_nOutputField", 3 ) == 3:
				case "C_INIT_RemapParticleCountToScalar":
					ConfigureByIndex( effect, op );
					break;
				case "C_INIT_RemapScalarToVector" when op.Index( "m_nFieldOutput" ) == 0 && op.Index( "m_nFieldInput" ) == 18:
					ConfigureBurstProfile( effect, op );
					break;
				case "C_INIT_MoveBetweenPoints":
					var travel = go.AddComponent<ParticleTravel>();
					travel.Speed = op.Number( "m_flSpeedMin" );
					travel.MaxSpeed = op.Number( "m_flSpeedMax", travel.Speed );
					break;
				case "C_INIT_CreateSequentialPathV2":
				case "C_INIT_CreateAlongPath":
					AddPath( op );
					break;
				case "C_INIT_CreateFromParentParticles" when parent?.Effect is not null:
				case "C_INIT_InheritFromParentParticles" when parent?.Effect is not null:
					Inherit( op );
					break;
				case "C_INIT_CreateOnGrid":
					var grid = go.AddComponent<ParticleGrid>();
					grid.Count = new( op.Index( "m_nXCount", 1 ), op.Index( "m_nYCount", 1 ), op.Index( "m_nZCount", 1 ) );
					grid.Spacing = new( op.Number( "m_nXSpacing", 1 ), op.Number( "m_nYSpacing", 1 ), op.Number( "m_nZSpacing", 1 ) );
					grid.Center = op.Flag( "m_bCenter", true );
					break;
				case "C_INIT_PositionPlaceOnGround":
					var placement = go.AddComponent<ParticleGroundPlacement>();
					placement.Distance = ControlValue( op.Input( "m_flMaxTraceLength" ) ) ?? op.Number( "m_flMaxTraceLength", 128 );
					placement.OnMiss = op.Text( "m_nTraceMissBehavior" ) switch
					{
						"PARTICLE_TRACE_MISS_BEHAVIOR_KILL" => ParticleGroundPlacement.TraceMiss.Kill,
						"PARTICLE_TRACE_MISS_BEHAVIOR_NONE" => ParticleGroundPlacement.TraceMiss.KeepPosition,
						_ => ParticleGroundPlacement.TraceMiss.TraceEnd
					};
					placement.OffsetOnHitOnly = op.Flag( "m_bOffsetonColOnly" );
					placement.Offset = op.Number( "m_flOffset" );
					placement.RadiusOffset = op.Number( "m_flOffsetByRadiusFactor" );
					placement.AlignToNormal = op.Flag( "m_bSetNormal" );
					break;
				case "C_INIT_PositionOffset":
					var offset = go.AddComponent<ParticleOffset>();
					offset.Offset = Range( op.Vector( "m_OffsetMin" ), op.Vector( "m_OffsetMax" ) );
					offset.RelativeSize = op.Flag( "m_bProportional" );
					offset.Local = op.Flag( "m_bLocalCoords" );
					break;
				case "C_INIT_InitialVelocityNoise":
					var noise = go.AddComponent<ParticleVelocityNoise>();
					if ( op.Input( "m_TransformInput" ) is { } space && space.Text( "m_nType" ) is null or "PT_TYPE_CONTROL_POINT" )
						noise.VelocitySpace = Point( space.Index( "m_nControlPoint" ) );
					noise.Minimum = op.Vector( "m_vecOutputMin" );
					noise.Maximum = op.Vector( "m_vecOutputMax" );
					noise.SpatialFrequency = op.Number( "m_flNoiseScaleLoc" );
					noise.TemporalFrequency = op.Number( "m_flNoiseScale", 1 );
					noise.Offset = op.Number( "m_flOffset" );
					noise.Strength = CollectionCurve( op.Input( "m_flOpStrength" ) );
					break;
				case "C_INIT_VelocityRandom":
					effect.StartVelocity = Range( op.Number( "m_fSpeedMin" ), op.Number( "m_fSpeedMax" ) );
					goto case "C_INIT_CreateWithinSphereTransform";
				case "C_INIT_CreateWithinSphere":
				case "C_INIT_CreateWithinSphereTransform":
					var min = op.Vector( "m_LocalCoordinateSystemSpeedMin" );
					var max = op.Vector( "m_LocalCoordinateSystemSpeedMax" );
					if ( min != Vector3.Zero || max != Vector3.Zero )
						go.AddComponent<ParticleLocalVelocity>().Velocity = Range( min, max );
					break;
			}
		}
	}

	void ConfigureMotion( GameObject go, ParticleEffect effect )
	{
		foreach ( var op in operators )
		{
			switch ( op.Text( "_class" ) )
			{
				case "C_OP_OscillateScalar" when op.Index( "m_nField" ) is 4 or 12 or 20:
					var oscillation = go.AddComponent<ParticleAngularOscillation>();
					oscillation.Rate = Range( op.Number( "m_RateMin" ), op.Number( "m_RateMax" ) );
					oscillation.Frequency = Range( op.Number( "m_FrequencyMin", 1 ), op.Number( "m_FrequencyMax", 1 ) );
					oscillation.RelativeTime = op.Flag( "m_bProportional", true );
					oscillation.Axis = op.Index( "m_nField" ) switch
					{
						4 => new Angles( 0, 0, 1 ),
						12 => new Angles( 0, 1, 0 ),
						_ => new Angles( 1, 0, 0 )
					};
					break;
				case "C_OP_RampScalarLinearSimple":
				case "C_OP_RampScalarLinear":
					var field = op.Index( "m_nField", 3 );
					if ( field is not (3 or 4 or 12 or 20) ) break;
					var simple = op.Text( "_class" ) == "C_OP_RampScalarLinearSimple";
					var ramp = go.AddComponent<ParticleRamp>();
					ramp.Channel = field switch
					{
						4 => ParticleRamp.Target.Roll,
						12 => ParticleRamp.Target.Yaw,
						20 => ParticleRamp.Target.Pitch,
						_ => ParticleRamp.Target.Size
					};
					var units = field == 3 ? 2 : 180 / MathF.PI;
					ramp.Rate = simple ? op.Number( "m_Rate" ) * units : Range( op.Number( "m_RateMin" ) * units, op.Number( "m_RateMax" ) * units );
					ramp.Start = simple ? op.Number( "m_flStartTime" ) : Range( op.Number( "m_flStartTime_min" ), op.Number( "m_flStartTime_max" ) );
					ramp.End = simple ? op.Number( "m_flEndTime", 1 ) : Range( op.Number( "m_flEndTime_min", 1 ), op.Number( "m_flEndTime_max", 1 ) );
					ramp.RelativeTime = !simple && op.Flag( "m_bProportionalOp", true );
					break;
				case "C_OP_InheritFromParentParticlesV2" when parent?.Effect is not null && op.Index( "m_nFieldOutput", 3 ) == 0:
					var inheritance = go.GetOrAddComponent<ParticleInheritance>();
					inheritance.Source = parent.Effect;
					inheritance.FollowPosition = true;
					break;
				case "C_OP_DampenToCP":
					var damp = go.AddComponent<ParticleDamping>();
					damp.Center = Point( op.Index( "m_nControlPointNumber" ) );
					damp.Range = op.Number( "m_flRange", 100 );
					damp.Exponent = op.Number( "m_flScale", 1 );
					damp.Strength = op.Number( "m_flOpStrength", 1 );
					damp.FadeOut = new( op.Number( "m_flOpStartFadeOutTime" ), op.Number( "m_flOpEndFadeOutTime" ) );
					break;
				case "C_OP_PositionLock":
					var anchor = op.Input( "m_TransformInput" ).Index( "m_nControlPoint", op.Index( "m_nControlPointNumber" ) );
					if ( anchor == 0 && op.Number( "m_flRange" ) <= 0 )
					{
						effect.LocalSpace = ControlValue( op.Input( "m_flOpStrength" ) ) ?? op.Value( "m_flOpStrength", 1 );
						break;
					}
					var follow = go.AddComponent<ParticlePositionLock>();
					follow.Target = Point( anchor );
					follow.Range = op.Number( "m_flRange" );
					follow.Strength = op.Number( "m_flOpStrength", 1 );
					break;
				case "C_OP_BasicMovement":
					var gravity = op.Vector( "m_Gravity" );
					var drag = op.Number( "m_fDrag" );
					if ( CollectionCurve( op.Input( "m_flOpStrength" ) ) is { } weight )
					{
						// A temporary force can be layered over the constant movement operator.
						var movement = go.AddComponent<ParticleAcceleration>();
						movement.Acceleration = gravity;
						movement.Strength = weight;
						movement.Drag = drag;
						break;
					}
					effect.ForceDirection += gravity * op.Number( "m_flOpStrength", 1 );
					effect.ForceSpace = ParticleEffect.SimulationSpace.World;
					effect.Force = !effect.ForceDirection.IsNearlyZero();
					if ( drag > 0 ) go.AddComponent<ParticleDrag>().Drag = drag;
					break;
				case "C_OP_MaxVelocity":
					var limit = go.AddComponent<ParticleSpeedLimit>();
					limit.Maximum = op.Value( "m_flMaxVelocity" );
					limit.Minimum = op.Value( "m_flMinVelocity" );
					break;
			}
		}

		foreach ( var op in data.Entries( "m_ForceGenerators" ) )
		{
			switch ( op.Text( "_class" ) )
			{
				case "C_OP_PerParticleForce" when op.Input( "m_vForce" ).Text( "m_nType" ) == "PVEC_TYPE_LITERAL":
					var spaceIndex = op.Index( "m_nCP", -1 );
					if ( spaceIndex > 0 ) break;

					var scale = op.Input( "m_flForceScale" );
					var strength = op.Value( "m_flForceScale", 1 );
					if ( scale.Text( "m_nType" ) == "PF_TYPE_PARTICLE_FLOAT" )
					{
						// A scratch scalar shared by all three axes preserves the direction of the force.
						var fieldIndex = scale.Index( "m_nScalarAttribute" );
						if ( fieldIndex is not (26 or 27) || scale.Text( "m_nMapType" ) != "PF_MAP_TYPE_DIRECT" ) break;
						var init = initializers.LastOrDefault( i => i.Text( "_class" ) == "C_INIT_InitFloat" && i.Index( "m_nOutputField" ) == fieldIndex );
						if ( init is null ) break;
						strength = init.Value( "m_InputValue" );
					}

					var acceleration = go.AddComponent<ParticleAcceleration>();
					acceleration.Local = spaceIndex == 0;
					acceleration.Acceleration = op.Vector( "m_vForce" );
					acceleration.Scale = strength;
					break;
				case "C_OP_LocalAccelerationForce":
					var local = go.AddComponent<ParticleAcceleration>();
					local.Local = true;
					var vector = op.Input( "m_vecAccel" );
					local.Acceleration = vector.Text( "m_nType" ) == "PVEC_TYPE_FLOAT_COMPONENTS"
						? new ParticleVector3
						{
							X = vector.Value( "m_FloatComponentX" ),
							Y = vector.Value( "m_FloatComponentY" ),
							Z = vector.Value( "m_FloatComponentZ" )
						}
						: op.Vector( "m_vecAccel" );
					break;
				case "C_OP_RandomForce":
					var force = go.AddComponent<ParticleAcceleration>();
					force.Acceleration = Range( op.Vector( "m_MinForce" ), op.Vector( "m_MaxForce" ) );
					break;
				case "C_OP_AttractToControlPoint":
					var attractor = go.AddComponent<ParticleAttractor>();
					attractor.Target = Point( op.Input( "m_TransformInput" ).Index( "m_nControlPoint" ) );
					attractor.Force = op.Value( "m_fForceAmount" );
					break;
				case "C_OP_TwistAroundAxis":
					var vortex = go.AddComponent<ParticleVortex>();
					vortex.Axis = op.Vector( "m_TwistAxis", Vector3.Up );
					vortex.Local = op.Flag( "m_bLocalSpace" );
					vortex.Strength = op.Value( "m_fForceAmount" );
					break;
			}
		}
	}
}
