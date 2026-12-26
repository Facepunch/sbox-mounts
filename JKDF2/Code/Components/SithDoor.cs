using System;

namespace SithEngine;

[Title( "Sith Door" )]
[Category( "Sith Engine" )]
[Icon( "door_sliding" )]
[Library( "sith_door" )]
public sealed class SithDoor : Component, Component.IPressable
{
	public enum DoorState
	{
		Closed,
		Opening,
		Open,
		Closing
	}

	[Property] public List<Transform> Frames { get; set; } = [];
	[Property] public float MoveSpeed { get; set; } = 320f;
	[Property] public float SleepTime { get; set; } = 2f;
	[Property] public bool AutoOpenProximity { get; set; } = false;
	[Property] public string StartSoundUrl { get; set; }
	[Property] public string MoveSoundUrl { get; set; }
	[Property] public string StopSoundUrl { get; set; }
	[Property] public float MoveSoundVolume { get; set; } = 0.5f;
	[Property] public List<SithDoor> LinkedDoors { get; set; } = [];

	public DoorState State { get; private set; } = DoorState.Closed;

	private float _waitUntil;
	private SoundFile _startSound;
	private SoundFile _moveSound;
	private SoundFile _stopSound;
	private SoundHandle _moveHandle;

	protected override void OnStart()
	{
		// Keep sliding doors excluded from NavMesh geometry so closed doorways remain pathable for NPCs.
		GameObject.Tags.Add( "nonav" );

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
		TriggerGroup();
		return true;
	}

	public void TriggerGroup()
	{
		Open();
		foreach ( var linked in LinkedDoors )
		{
			if ( linked.IsValid() && linked != this )
				linked.Open();
		}
	}

	public bool TryOpenByNpc( GameObject npc )
	{
		if ( Frames.Count < 2 )
			return false;

		if ( State == DoorState.Closed || State == DoorState.Closing )
		{
			TriggerGroup();
			return true;
		}

		if ( State == DoorState.Open )
		{
			_waitUntil = Time.Now + MathF.Max( 0.25f, SleepTime );
			return true;
		}

		return false;
	}

	public void Open()
	{
		if ( Frames.Count < 2 )
			return;

		if ( State == DoorState.Closed || State == DoorState.Closing )
		{
			State = DoorState.Opening;
			StartMoveAudio();
			SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.Noise, WorldPosition, GameObject, 1.5f, GameObject, 1.2f );
		}
		else if ( State == DoorState.Open )
		{
			_waitUntil = Time.Now + MathF.Max( 0.25f, SleepTime );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Frames.Count < 2 )
			return;

		if ( State == DoorState.Closed )
		{
			if ( AutoOpenProximity )
			{
				var doorPos = WorldPosition;
				bool triggered = false;
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					if ( player.IsValid() && player.WorldPosition.DistanceSquared( doorPos ) <= 96f * 96f )
					{
						TriggerGroup();
						triggered = true;
						break;
					}
				}

				if ( !triggered )
				{
					foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
					{
						if ( npc.IsValid() && npc.Health >= 1f && npc.WorldPosition.DistanceSquared( doorPos ) <= 108f * 108f )
						{
							TriggerGroup();
							break;
						}
					}
				}
			}
			return;
		}

		if ( State == DoorState.Open )
		{
			if ( Time.Now >= _waitUntil )
			{
				State = DoorState.Closing;
				StartMoveAudio();
			}
			return;
		}

		MaintainMoveAudio();

		var target = State == DoorState.Opening ? Frames[1] : Frames[0];
		if ( SithMount.StepTransformTowards( GameObject, target, MathF.Max( 16f, MoveSpeed ) * Time.Delta ) )
		{
			StopMoveAudio();
			SithMount.PlaySoundAtPosition( _stopSound, WorldPosition );

			if ( State == DoorState.Opening )
			{
				State = DoorState.Open;
				_waitUntil = Time.Now + MathF.Max( 0.25f, SleepTime );
			}
			else
			{
				State = DoorState.Closed;
			}
		}
	}

	private void StartMoveAudio()
	{
		SithMount.PlaySoundAtPosition( _startSound, WorldPosition );
		SithMount.MaintainLoopAtPosition( ref _moveHandle, _moveSound, WorldPosition, MoveSoundVolume );
	}

	private void MaintainMoveAudio() => SithMount.MaintainLoopAtPosition( ref _moveHandle, _moveSound, WorldPosition, MoveSoundVolume );

	private void StopMoveAudio() => SithMount.StopSoundHandle( ref _moveHandle );
}
