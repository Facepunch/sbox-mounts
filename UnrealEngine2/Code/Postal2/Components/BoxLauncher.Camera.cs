using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class BoxLauncher : PlayerController.IEvents
{
	[Property] public SoundFile SwitchSound { get; set; }
	[Sync( SyncFlags.FromHost )] bool cameraMode { get; set; }
	[Sync( SyncFlags.FromHost )] LaunchedBox controlled { get; set; }
	[Sync] internal Vector2 Steering { get; private set; }

	public override void SecondaryAttack()
	{
		if ( controlled.IsValid() ) ExitCamera();
		else SwitchMode();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SwitchMode()
	{
		if ( !IsActive || controlled.IsValid() || release.HasValue ) return;
		cameraMode = !cameraMode;
		PlaySwitch();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitch() => PlayHolderSound( SwitchSound );

	void PlayerController.IEvents.PreInput()
	{
		if ( IsProxy || !IsActive || !controlled.IsValid() ) return;
		var move = Input.AnalogMove;
		Steering = new( Math.Sign( move.y ), -Math.Sign( move.x ) );
		Input.AnalogMove = default;
		if ( Input.Pressed( "jump" ) )
		{
			Input.ReleaseAction( "jump" );
			Steering = default;
			ExitCamera();
		}
		else if ( Input.Pressed( "use" ) )
		{
			Input.ReleaseAction( "use" );
			ActivateBox();
		}
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ActivateBox()
	{
		if ( !IsActive || !controlled.IsValid() ) return;
		controlled.BlowUp();
		StopControl();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ExitCamera() => StopControl();

	void StopControl()
	{
		if ( controlled.IsValid() ) controlled.GameObject.Destroy();
		controlled = null;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !controlled.IsValid() )
		{
			base.ModifyCamera( camera, ref view );
			return;
		}
		var focus = controlled.WorldPosition + Vector3.Up * controlled.Radius;
		view.Position = Scene.Trace.Ray( focus, focus - view.Rotation.Forward * (15 * controlled.Radius) )
			.IgnoreGameObjectHierarchy( controlled.GameObject ).WithoutTags( "trigger" ).Run().EndPosition;
	}
}
