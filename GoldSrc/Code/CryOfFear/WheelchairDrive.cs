using System;
using GoldSrc.HalfLife;
using GoldSrc.Maps;
using Sandbox.Movement;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed partial class WheelchairDrive : MoveModeWalk
{
	const float SeatHeight = 55;
	const float PushSpeed = 50.5f;
	const float MaxSpeed = 220;
	const float MaxTurnSpeed = 25;
	const float TurnImpulse = 15;
	const float DecayInterval = 0.1f;
	const float SpeedRetention = 0.85f;
	const float CycleTime = 40f / 30;
	const float MotionGrace = 0.5f;

	[Property, Sync( SyncFlags.FromHost )] public bool Riding { get; set; }
	[Sync] public float Heading { get; private set; }
	[Sync] string Sequence { get; set; } = "idle";
	[Sync] TimeSince SequenceTime { get; set; }
	internal MapState Scenario { get; set; }
	internal bool DeathHandled { get; set; }

	(float Height, float Radius, float Jump, string DuckButton, bool Animate, bool Footsteps, bool RendererEnabled)? _original;
	int _direction, _steering;
	TimeUntil _moveUntil;
	float _nextPush, _yawSpeed, _decayTime;

	public override int Score( PlayerController controller ) => Riding ? 200 : -100;

	public override void OnModeBegin()
	{
		base.OnModeBegin();
		_original = (Controller.BodyHeight, Controller.BodyRadius, Controller.JumpSpeed, Controller.DuckButton,
			Controller.UseAnimatorControls, Controller.EnableFootstepSounds, Controller.Renderer?.Enabled ?? false);
		Controller.BodyHeight = 72;
		Controller.BodyRadius = 12;
		Controller.JumpSpeed = 0;
		Controller.DuckButton = null;
		Controller.UseAnimatorControls = false;
		Controller.EnableFootstepSounds = false;
		if ( Controller.Renderer.IsValid() ) Controller.Renderer.Enabled = false;
		StepUpHeight = 4;
		StepDownHeight = 4;
		_yawSpeed = _decayTime = 0;
		_direction = _steering = 0;
		_moveUntil = 0;
		if ( !IsProxy )
		{
			Heading = Controller.EyeAngles.yaw;
			SetSequence( "idle" );
		}
	}

	public override Transform CalculateEyeTransform() =>
		new( Controller.WorldPosition + Vector3.Up * SeatHeight, Controller.EyeAngles.ToRotation() );

	public override Vector3 UpdateMove( Rotation eyes, Vector3 input )
	{
		var reloading = Controller.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is BaseCombatWeapon { IsReloading: true };
		if ( !reloading && MathF.Abs( input.x ) >= 0.1f )
		{
			_direction = Math.Sign( input.x );
			_moveUntil = MotionGrace;
		}
		else if ( reloading || _moveUntil <= 0 ) _direction = 0;
		_steering = reloading || MathF.Abs( input.y ) < 0.1f ? 0 : Math.Sign( input.y );
		SetSequence( reloading ? "reload" : _direction > 0 ? "forward" : _direction < 0 ? "back" : "idle" );
		return Rotation.FromYaw( Heading ).Forward * (_direction * MaxSpeed);
	}

	public override void AddVelocity()
	{
		if ( IsProxy || !Riding || !Controller.Body.MotionEnabled ) return;
		var velocity = Controller.Body.Velocity;
		var horizontal = velocity.WithZ( 0 );
		_decayTime += Time.Delta;
		while ( _decayTime >= DecayInterval )
		{
			_decayTime -= DecayInterval;
			horizontal *= SpeedRetention;
			_yawSpeed *= SpeedRetention;
		}

		if ( _steering != 0 )
			_yawSpeed = (_yawSpeed + _steering * TurnImpulse).Clamp( -MaxTurnSpeed, MaxTurnSpeed );
		var turn = _yawSpeed * Time.Delta;
		Heading += turn;
		Controller.EyeAngles = Controller.EyeAngles.WithYaw( Controller.EyeAngles.yaw + turn );
		if ( _direction != 0 && SequenceTime >= _nextPush )
		{
			_nextPush += CycleTime;
			horizontal += Rotation.FromYaw( Heading ).Forward * (_direction * PushSpeed);
		}
		Controller.Body.Velocity = horizontal.ClampLength( MaxSpeed ).WithZ( velocity.z );
	}

	void SetSequence( string name )
	{
		if ( name == Sequence ) return;
		Sequence = name;
		SequenceTime = 0;
		_nextPush = PushContact( name );
	}

	// The model pushes the wheels on frame 5 going forward and frame 20 in reverse.
	static float PushContact( string name ) => name == "forward" ? 5f / 30 : 20f / 30;

	internal void Exit()
	{
		if ( !Riding ) return;
		Riding = false;
		Scenario = null;
		if ( !IsProxy && Controller.Body.IsValid() ) Controller.Body.Velocity = Vector3.Zero;
	}

	public override void OnModeEnd( MoveMode next )
	{
		base.OnModeEnd( next );
		if ( !Riding && !IsProxy && Controller.Body.IsValid() ) Controller.Body.Velocity = Vector3.Zero;
		RestorePlayer();
	}

	void RestorePlayer()
	{
		if ( _original is not { } original || !Controller.IsValid() ) return;
		_original = null;
		Controller.BodyHeight = original.Height;
		Controller.BodyRadius = original.Radius;
		Controller.JumpSpeed = original.Jump;
		Controller.DuckButton = original.DuckButton;
		Controller.UseAnimatorControls = original.Animate;
		Controller.EnableFootstepSounds = original.Footsteps;
		if ( Controller.Renderer.IsValid() ) Controller.Renderer.Enabled = original.RendererEnabled;
		RemovePresentation();
	}

	protected override void OnUpdate()
	{
		if ( !Riding || Controller.Mode != this ) return;
		if ( Networking.IsHost && MapState.PlayerVitals( Controller ) is not { Health: > 0 } )
		{
			Exit();
			return;
		}
		if ( !Application.IsDedicatedServer ) UpdatePresentation();
	}

	protected override void OnDestroy() => RestorePlayer();
}
