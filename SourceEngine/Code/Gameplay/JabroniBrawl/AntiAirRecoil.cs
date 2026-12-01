using System;
using Sandbox.Movement;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class AntiAirRecoil : Component
{
	const float Knockback = 200;
	const float MaxLaunchSpeed = 500;
	const float RecoveryTime = 0.5f;
	// The original movement bias is 0.1 at the midpoint of the recovery.
	static readonly float RecoveryExponent = MathF.Log( 0.1f ) / MathF.Log( 0.5f );

	PlayerController _player;
	TimeSince _age;
	IDisposable _beforeStep;
	IDisposable _afterStep;
	MoveModeWalk _walk;
	float _groundAcceleration;
	float _airAcceleration;
	float _friction;
	float _scale;

	internal static void Apply( PlayerController player, Vector3 forward )
	{
		if ( !player.Body.IsValid() || !player.Body.MotionEnabled ) return;

		var velocity = player.Body.Velocity;
		var kick = forward * (Knockback * 5);
		if ( player.IsOnGround && kick.z <= 0 )
			kick.z = -MathF.Max( kick.z, Knockback * 2.5f );

		velocity.z = MathF.Max( 0, velocity.z );
		player.PreventGrounding( 0.05f );
		player.Body.Velocity = (velocity - kick).ClampLength( MathF.Max( velocity.Length, MaxLaunchSpeed ) );

		var recoil = player.GameObject.Children.Select( child => child.GetComponent<AntiAirRecoil>() )
			.FirstOrDefault( value => value.IsValid() );
		if ( !recoil.IsValid() )
		{
			var go = new GameObject( player.GameObject, false, "Anti-Air Cannon recoil" ) { NetworkMode = NetworkMode.Never };
			recoil = go.AddComponent<AntiAirRecoil>();
			recoil._player = player;
			go.Enabled = true;
		}
		recoil._age = 0;
	}

	protected override void OnEnabled()
	{
		_beforeStep = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, ApplyMovementPenalty, nameof( AntiAirRecoil ), "Apply recoil movement penalty" );
		_afterStep = Scene.AddHook( GameObjectSystem.Stage.FinishFixedUpdate, 0, RestoreMovement, nameof( AntiAirRecoil ), "Restore movement settings" );
	}

	void ApplyMovementPenalty()
	{
		if ( !_player.IsValid() || _player.IsProxy || _age >= RecoveryTime )
		{
			GameObject.Destroy();
			return;
		}
		if ( _player.Mode is not MoveModeWalk walk ) return;

		_walk = walk;
		_scale = MathF.Pow( (_age / RecoveryTime).Clamp( 0, 1 ), RecoveryExponent );
		_groundAcceleration = walk.GroundAcceleration;
		_airAcceleration = walk.AirAcceleration;
		_friction = walk.Friction;
		walk.GroundAcceleration *= _scale;
		walk.AirAcceleration *= _scale;
		walk.Friction *= _scale;
	}

	void RestoreMovement()
	{
		if ( !_walk.IsValid() ) return;
		if ( _walk.GroundAcceleration == _groundAcceleration * _scale ) _walk.GroundAcceleration = _groundAcceleration;
		if ( _walk.AirAcceleration == _airAcceleration * _scale ) _walk.AirAcceleration = _airAcceleration;
		if ( _walk.Friction == _friction * _scale ) _walk.Friction = _friction;
		_walk = null;
	}

	protected override void OnDisabled()
	{
		_beforeStep?.Dispose();
		_afterStep?.Dispose();
		RestoreMovement();
	}
}
