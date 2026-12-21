using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public abstract partial class Weapon : BaseCombatWeapon.IEvents
{
	public sealed record Shake( Vector3 Magnitude, Vector3 Rate, float Time );
	public sealed record ViewMotion( float Bob, float GroundSpeed, float Damping, Shake Rotation, Shake Offset );
	[Property] public ViewMotion Motion { get; set; }

	[ConVar( "postal2_weapon_bob", ConVarFlags.Saved, Help = "Bob the first-person view and weapon while moving." )]
	public static bool WeaponBob { get; set; } = true;

	float bobTime;
	Vector3 walkBob;
	Rotation cameraKick = Rotation.Identity;
	ShakeState rotationShake, offsetShake;

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( weapon != this || name != WeaponEvents.Attack || IsProxy || Holder is not PlayerController { IsProxy: false } || Motion is null ) return;
		rotationShake.Start( Motion.Rotation );
		offsetShake.Start( Motion.Offset );
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( Motion is null || Holder is not PlayerController player ) return;
		if ( player.ThirdPerson )
		{
			ResetViewMotion();
			return;
		}

		float dt = Time.Delta;
		float speed = player.Velocity.WithZ( 0 ).Length;
		var right = Rotation.FromYaw( view.Rotation.Angles().yaw ).Right;
		if ( !WeaponBob )
		{
			bobTime = 0;
			walkBob = default;
		}
		else if ( player.IsSwimming )
		{
			walkBob = Motion.Bob * speed * (right * 0.5f * MathF.Sin( 4 * Time.Now ) + Vector3.Up * 1.5f * MathF.Sin( 8 * Time.Now ));
		}
		else if ( player.IsOnGround && Motion.GroundSpeed > 0 )
		{
			bool moving = speed > 10 * Units.InchesPerUnit;
			bobTime += dt * (moving ? 0.3f + 0.7f * speed / Motion.GroundSpeed : 0.2f);
			walkBob = Motion.Bob * speed * (right * MathF.Sin( 8 * bobTime ) + Vector3.Up * (moving ? 0.75f * MathF.Sin( 16 * bobTime ) : 0));
		}
		else
		{
			bobTime = 0;
			walkBob *= 1 - MathF.Min( 1, 8 * dt );
		}

		var offset = offsetShake.Advance( dt );
		view.Position += walkBob + view.Rotation * offset.WithY( -offset.y ) * Units.InchesPerUnit;
		var turn = rotationShake.Advance( dt ) * (360f / 65536);
		if ( turn == Vector3.Zero )
		{
			cameraKick = Rotation.Identity;
			return;
		}
		var original = view.Rotation;
		view.Rotation = (original.Angles() + new Angles( -turn.x, -turn.y, turn.z )).ToRotation();
		cameraKick = original.Inverse * view.Rotation;
	}

	void ResetViewMotion()
	{
		walkBob = default;
		bobTime = 0;
		cameraKick = Rotation.Identity;
		rotationShake = offsetShake = default;
	}

	struct ShakeState
	{
		Vector3 limit, rate, time, value;

		public void Start( Shake shake )
		{
			if ( shake is null || shake.Magnitude.LengthSquared <= limit.LengthSquared ) return;
			limit = shake.Magnitude;
			rate = shake.Rate;
			time = Vector3.One * shake.Time;
		}

		public Vector3 Advance( float dt )
		{
			if ( rate == Vector3.Zero ) return value;
			value += rate * dt;
			for ( int i = 0; i < 3; i++ )
			{
				if ( rate[i] == 0 || MathF.Abs( value[i] ) < MathF.Abs( limit[i] ) ) continue;
				value[i] = limit[i];
				if ( time[i] <= 1 )
				{
					limit[i] = rate[i] = value[i] = 0;
					continue;
				}

				// Reverse at each peak and shorten the return stroke near the end.
				limit[i] *= time[i] * MathF.Abs( limit[i] / rate[i] ) <= 1 ? 1 / time[i] - 1 : -1;
				time[i] -= dt;
				rate[i] = -rate[i];
			}
			return value;
		}
	}
}
