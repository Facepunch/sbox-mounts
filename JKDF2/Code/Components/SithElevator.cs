using System;

namespace SithEngine;

[Title( "Sith Elevator" )]
[Category( "Sith Engine" )]
[Icon( "elevator" )]
[Library( "sith_elevator" )]
public sealed class SithElevator : Component, Component.IPressable
{
	public enum ElevatorState
	{
		IdleAtBase,
		WaitingToStart,
		Moving,
		WaitingAtStop
	}

	[Property] public List<Transform> Frames { get; set; } = [];
	[Property] public float MoveSpeed { get; set; } = 160f;
	[Property] public float StartWait { get; set; } = 0.25f;
	[Property] public float SleepTime { get; set; } = 2f;
	[Property] public bool AutoTriggerOnStand { get; set; } = true;
	[Property] public string StartSoundUrl { get; set; }
	[Property] public string MoveSoundUrl { get; set; }
	[Property] public string StopSoundUrl { get; set; }
	[Property] public float MoveSoundVolume { get; set; } = 1f;

	public ElevatorState State { get; private set; } = ElevatorState.IdleAtBase;

	private int _targetFrameIndex;
	private int _direction = 1;
	private float _waitUntil;
	private SoundFile _startSound;
	private SoundFile _moveSound;
	private SoundFile _stopSound;
	private SoundHandle _moveHandle;

	protected override void OnStart()
	{
		if ( Frames.Count == 0 )
			Frames.Add( WorldTransform );

		if ( !string.IsNullOrWhiteSpace( StartSoundUrl ) )
			_startSound = SoundFile.Load( StartSoundUrl );
		if ( !string.IsNullOrWhiteSpace( MoveSoundUrl ) )
			_moveSound = SoundFile.Load( MoveSoundUrl );
		if ( !string.IsNullOrWhiteSpace( StopSoundUrl ) )
			_stopSound = SoundFile.Load( StopSoundUrl );
	}

	protected override void OnDisabled() => StopMoveAudio();

	protected override void OnDestroy() => StopMoveAudio();

	public bool Press( Component.IPressable.Event e )
	{
		Activate();
		return true;
	}

	public void Activate()
	{
		if ( Frames.Count < 2 || State != ElevatorState.IdleAtBase )
			return;

		_direction = 1;
		_targetFrameIndex = 1;
		_waitUntil = Time.Now + MathF.Max( 0.05f, StartWait );
		State = ElevatorState.WaitingToStart;
	}

	protected override void OnFixedUpdate()
	{
		if ( Frames.Count < 2 )
			return;

		if ( State == ElevatorState.IdleAtBase )
		{
			if ( AutoTriggerOnStand )
			{
				var platPos = WorldPosition;
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					if ( !player.IsValid() )
						continue;

					var diff = player.WorldPosition - platPos;
					float distXySq = diff.x * diff.x + diff.y * diff.y;
					if ( distXySq <= 96f * 96f && diff.z >= -16f && diff.z <= 96f )
					{
						Activate();
						break;
					}
				}
			}
			return;
		}

		if ( State == ElevatorState.WaitingToStart || State == ElevatorState.WaitingAtStop )
		{
			if ( Time.Now < _waitUntil )
				return;

			if ( State == ElevatorState.WaitingToStart )
			{
				StartMoveAudio();
				State = ElevatorState.Moving;
			}
			else
			{
				AdvanceNextStop();
			}
			return;
		}

		MaintainMoveAudio();

		var target = Frames[_targetFrameIndex];
		if ( SithMount.StepTransformTowards( GameObject, target, MathF.Max( 16f, MoveSpeed ) * Time.Delta ) )
		{
			StopMoveAudio();
			SithMount.PlaySoundAtPosition( _stopSound, WorldPosition );

			if ( _targetFrameIndex == 0 && _direction < 0 )
			{
				State = ElevatorState.IdleAtBase;
			}
			else
			{
				_waitUntil = Time.Now + MathF.Max( 0.25f, SleepTime );
				State = ElevatorState.WaitingAtStop;
			}
		}
	}

	private void AdvanceNextStop()
	{
		if ( _direction > 0 )
		{
			if ( _targetFrameIndex + 1 < Frames.Count )
			{
				_targetFrameIndex++;
			}
			else
			{
				_direction = -1;
				_targetFrameIndex = Math.Max( 0, Frames.Count - 2 );
			}
		}
		else
		{
			_targetFrameIndex = Math.Max( 0, _targetFrameIndex - 1 );
		}

		StartMoveAudio();
		State = ElevatorState.Moving;
	}

	private void StartMoveAudio()
	{
		SithMount.PlaySoundAtPosition( _startSound, WorldPosition );
		SithMount.MaintainLoopAtPosition( ref _moveHandle, _moveSound, WorldPosition, MoveSoundVolume );
	}

	private void MaintainMoveAudio() => SithMount.MaintainLoopAtPosition( ref _moveHandle, _moveSound, WorldPosition, MoveSoundVolume );

	private void StopMoveAudio() => SithMount.StopSoundHandle( ref _moveHandle );
}
