using System;

namespace GoldSrc.ConditionZeroDeletedScenes;

/// <summary>One GoldSrc gunship steering update. Angular rates are in degrees per second.</summary>
internal readonly record struct GunshipSteering( Vector3 Velocity, Angles TurnRate, float Lift )
{
	// GoldSrc's aircraft pitch is positive up. Sandbox's pitch is positive down.
	internal static Rotation Basis( Angles angles ) => Rotation.From( -angles.pitch, angles.yaw, angles.roll );

	internal GunshipSteering Step( Vector3 position, Angles angles, Vector3 destination, Vector3 heading, float speed )
	{
		var tilt = new Angles( 5, 0, 0 );
		var turn = TurnRate;
		var predictedHeading = Basis( angles + turn * 2 + tilt );
		var side = heading.Dot( predictedHeading.Right );
		if ( side < 0 )
		{
			if ( turn.yaw < 60 ) turn.yaw += 8;
		}
		else if ( turn.yaw > -60 ) turn.yaw -= 8;
		turn.yaw *= 0.98f;

		var predicted = Basis( angles + turn + tilt );
		var projectedPosition = position + Velocity * 2 + predicted.Up * (Lift * 20) - Vector3.Up * 768;
		var basis = Basis( angles + tilt );
		var velocity = Velocity + basis.Up * Lift - Vector3.Up * 38.4f;
		var signedSpeed = basis.Forward.WithZ( 0 ).Dot( velocity.WithZ( 0 ) ) < 0 ? -velocity.Length : velocity.Length;
		var error = destination - projectedPosition;
		var slip = -error.Dot( basis.Right );
		if ( slip > 0 ) turn.roll += angles.roll > -30 && turn.roll > -15 ? -4 : 2;
		else turn.roll += angles.roll < 30 && turn.roll < 15 ? 4 : -2;

		var right = basis.Right;
		var drag = new Vector3( MathF.Abs( right.x ), MathF.Abs( right.y ), MathF.Abs( right.z ) );
		velocity *= (Vector3.One - drag * 0.05f) * 0.995f;

		var lift = Lift;
		if ( lift < 80 && projectedPosition.z < destination.z ) lift += 12;
		else if ( lift > 30 && projectedPosition.z > destination.z ) lift -= 8;

		var forward = error.Dot( basis.Forward );
		var predictedPitch = angles.pitch + turn.pitch;
		if ( forward > 0 && signedSpeed < speed && predictedPitch > -40 ) turn.pitch -= 12;
		else if ( forward < 0 && signedSpeed > -50 && predictedPitch < 20 ) turn.pitch += 12;
		else turn.pitch -= MathF.Sign( predictedPitch ) * 4;

		return new( velocity, turn, lift );
	}
}
