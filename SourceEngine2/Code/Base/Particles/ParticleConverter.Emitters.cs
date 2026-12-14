using Sandbox;
using System;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;
using static SourceEngine2.Base.ParticleData;

namespace SourceEngine2.Base;

sealed partial class ParticleConverter
{
	void AddEmitters( GameObject go, float delay, int snapshotCount )
	{
		var initial = data.Index( "m_nInitialParticles" );
		if ( initial > 0 )
		{
			var burst = AddEmitter( go );
			burst.Delay = delay;
			burst.Burst = initial;
		}

		foreach ( var op in data.Entries( "m_Emitters" ) )
		{
			if ( op.Number( "m_flInitFromKilledParentParticles" ) > 0 )
			{
				if ( parent?.Effect is null ) continue;
				var burst = parent.Root.AddComponent<ParticleDeathBurst>();
				burst.Target = Effect;
				burst.Count = op.Value( "m_nParticlesToEmit", 1 );
				foreach ( var input in initializers.Where( i => i.Text( "_class" ) == "C_INIT_InitFromParentKilled" ) )
				{
					switch ( input.Index( "m_nAttributeToCopy" ) )
					{
						case 2: burst.Velocity = true; break;
						case 4: burst.Roll = true; break;
						case 21: burst.Orientation = true; break;
					}
				}
				continue;
			}

			var emitter = AddEmitter( go );
			emitter.Delay = delay + op.Number( "m_flStartTime" );
			var duration = op.Number( "m_flEmissionDuration" );
			emitter.Duration = duration > 0 ? duration : float.MaxValue;
			switch ( op.Text( "_class" ) )
			{
				case "C_OP_InstantaneousEmitter":
					emitter.Burst = snapshotCount > 0 && op.Index( "m_nSnapshotControlPoint", -1 ) == data.Index( "m_nSnapshotControlPoint" )
						? snapshotCount : op.Value( "m_nParticlesToEmit", 1 );
					emitter.Duration = 0;
					break;
				case "C_OP_ContinuousEmitter":
					emitter.Rate = op.Value( "m_flEmitRate", 100, op.Number( "m_flEmissionScale", 1 ) );
					break;
				case "C_OP_MaintainEmitter":
					var fill = go.AddComponent<ParticlePopulation>();
					fill.Emitter = emitter;
					fill.Count = op.Value( "m_nParticlesToMaintain", 1 );
					break;
				case "C_OP_NoiseEmitter":
					var noise = go.AddComponent<ParticleEmissionNoise>();
					noise.Emitter = emitter;
					noise.Minimum = op.Number( "m_flOutputMin" );
					noise.Maximum = op.Number( "m_flOutputMax", 100 );
					noise.Frequency = op.Number( "m_flNoiseScale", 1 );
					break;
			}
		}
	}

	ParticleEmitter AddEmitter( GameObject go )
	{
		var shape = initializers.FirstOrDefault( op => op.Text( "_class" ) is
			"C_INIT_RingWave" or "C_INIT_CreateWithinSphere" or "C_INIT_CreateWithinSphereTransform" or "C_INIT_CreateWithinBox" );
		ParticleEmitter emitter;
		switch ( shape.Text( "_class" ) )
		{
			case "C_INIT_RingWave":
				var ring = go.AddComponent<ParticleRingEmitter>();
				ring.Radius = shape.Value( "m_flInitialRadius" );
				ring.Thickness = shape.Value( "m_flThickness" );
				ring.Flatness = 1;
				ring.VelocityFromCenter = Range( shape.Number( "m_flInitialSpeedMin" ), shape.Number( "m_flInitialSpeedMax" ) );
				emitter = ring;
				break;
			case "C_INIT_CreateWithinSphere":
			case "C_INIT_CreateWithinSphereTransform":
				var sphere = Point( shape.Input( "m_TransformInput" ).Index( "m_nControlPoint", shape.Index( "m_nControlPointNumber" ) ) ).AddComponent<ParticleSphereEmitter>();
				sphere.Radius = shape.Number( "m_fRadiusMax" );
				sphere.MinimumRadius = shape.Number( "m_fRadiusMin" );
				sphere.Velocity = 0;
				sphere.RadialVelocity = Range( shape.Number( "m_fSpeedMin" ), shape.Number( "m_fSpeedMax" ) );
				sphere.LocalDirection = shape.Flag( "m_bLocalCoords" );
				sphere.DistanceBias = shape.Vector( "m_vecDistanceBias", Vector3.One );
				sphere.NormalizeBias = sphere.DistanceBias != Vector3.One;
				var axes = shape.Vector( "m_vecDistanceBiasAbs" );
				if ( axes.x != 0 ) sphere.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.X;
				if ( axes.y != 0 ) sphere.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.Y;
				if ( axes.z != 0 ) sphere.OneSidedAxes |= ParticleSphereEmitter.EmitAxes.Z;
				emitter = sphere;
				break;
			default:
				var min = shape.Vector( "m_vecMin" );
				var max = shape.Vector( "m_vecMax" );
				var center = (min + max) * 0.5f;
				var point = Point( shape.Index( "m_nControlPointNumber" ) );
				var origin = center == Vector3.Zero ? point : new GameObject( point, true, "Emission" ) { LocalPosition = center };
				var box = origin.AddComponent<ParticleBoxEmitter>();
				box.Size = max - min;
				emitter = box;
				break;
		}
		emitter.Loop = false;
		emitter.Duration = 0;
		emitter.Burst = 0;
		return emitter;
	}
}
