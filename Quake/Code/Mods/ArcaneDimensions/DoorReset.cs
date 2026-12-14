using Door = Sandbox.Mapping.Door;

namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class DoorReset : Component
{
	[Property] public Door Door { get; set; }
	[Property] public Vector3 RestPosition { get; set; }
	[Property] public bool RequiresKey { get; set; }
	private bool closing;
	private float speed;
	private SoundEvent finishedSound;

	public void Activate()
	{
		if ( !Networking.IsHost || !Door.IsValid() ) return;
		Door.IsLocked = RequiresKey;
		if ( Door.State != Door.DoorState.Closed && !closing )
		{
			// Complete the native motor's close on its next physics update.
			closing = true;
			speed = Door.Speed;
			finishedSound = Door.CloseFinishedSound;
			Door.Speed = Door.SlideOffset.Length * 1000 + 1;
			Door.CloseFinishedSound = null;
			var sound = Door.CloseSound;
			var linked = Door.LinkedDoor;
			Door.CloseSound = null;
			Door.LinkedDoor = null;
			Door.Close();
			Door.LinkedDoor = linked;
			Door.CloseSound = sound;
		}
		Door.LocalPosition = RestPosition;
		Door.Transform.ClearInterpolation();
	}

	protected override void OnFixedUpdate()
	{
		if ( closing && Door.State == Door.DoorState.Closed ) RestoreMotion();
	}

	public void RestoreMotion()
	{
		if ( !closing || !Networking.IsHost ) return;
		Door.Speed = speed;
		Door.CloseFinishedSound = finishedSound;
		closing = false;
	}
}
