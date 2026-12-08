using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

/// <summary>Applies authored launch direction and per-axis velocity loss to particles.</summary>
public sealed class EmitterVelocity : Component
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public bool RotateVelocity { get; set; }
	[Property] public float ForwardSpeed { get; set; }
	[Property] public BBox VelocityLoss { get; set; }

	internal static void Apply( ParticleEffect effect, UnrealParticleEmitter layer, float units, float forwardSpeed = 0 )
	{
		var min = layer.Velocity.Mins * units;
		var max = layer.Velocity.Maxs * units;
		effect.InitialVelocity = new() { X = new( min.x, max.x ), Y = new( min.y, max.y ), Z = new( min.z, max.z ) };
		bool rotate = layer.CoordinateSystem == 0 && layer.RotationSource == 1 && layer.Velocity != default;
		if ( !rotate && forwardSpeed == 0 && layer.VelocityLoss == default ) return;
		var launch = effect.GameObject.AddComponent<EmitterVelocity>();
		launch.RotateVelocity = rotate;
		launch.VelocityLoss = layer.VelocityLoss;
		launch.ForwardSpeed = forwardSpeed * units;
	}

	protected override void OnEnabled()
	{
		if ( RotateVelocity || ForwardSpeed != 0 ) Effect.OnParticleCreated += OrientVelocity;
		if ( VelocityLoss != default ) Effect.OnPostStep += ApplyLoss;
	}

	protected override void OnDisabled()
	{
		Effect.OnParticleCreated -= OrientVelocity;
		Effect.OnPostStep -= ApplyLoss;
	}

	void ApplyLoss( float delta )
	{
		var loss = VelocityLoss;
		bool fixedLoss = loss.Mins == loss.Maxs;
		var factor = Vector3.One - loss.Mins * delta;
		foreach ( var particle in Effect.Particles )
		{
			if ( particle.Frame == 0 ) continue;
			// UE2 moves first, then samples each axis independently for the next step.
			particle.Velocity *= fixedLoss ? factor : Vector3.One - loss.RandomPointInside * delta;
		}
	}

	void OrientVelocity( Particle particle )
	{
		var rotation = WorldRotation;
		if ( RotateVelocity ) particle.Velocity = rotation * particle.Velocity;
		particle.Velocity += rotation.Forward * ForwardSpeed;
	}
}
