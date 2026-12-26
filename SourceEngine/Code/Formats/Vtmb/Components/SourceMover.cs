using System;
using Door = Sandbox.Mapping.Door;
using Button = Sandbox.Mapping.Button;

namespace Source1.Vtmb;

/// <summary>
/// What a moving brush entity does, worked out when the map is built (see <c>Map.Movers.cs</c>) and applied when the scene
/// starts: the engine's <see cref="Door"/> for doors and movelinears, its <see cref="Button"/> for
/// buttons, <see cref="SourceRotator"/> for <c>func_rotating</c>. It also attaches an object to its <c>parentname</c>,
/// so door knobs ride their doors, and hides a <c>StartHidden</c> one.
/// </summary>
[Hide]
public sealed class SourceMover : Component
{
	public enum MoverKind { None, Door, RotatingDoor, MoveLinear, Button, Rotating }

	[Property] public MoverKind Kind { get; set; }
	/// <summary>The target name of the mover this object rides, if any.</summary>
	[Property] public string ParentName { get; set; }
	[Property] public bool StartHidden { get; set; }
	/// <summary>Collision is left out: <c>func_rotating</c> flag 0x40, <c>func_movelinear</c> flag 8.</summary>
	[Property] public bool NotSolid { get; set; }

	[Property] public float Speed { get; set; }
	[Property] public bool StartOpen { get; set; }
	[Property] public bool Locked { get; set; }
	[Property] public bool Usable { get; set; }
	[Property] public bool AutoClose { get; set; }
	[Property] public float AutoCloseDelay { get; set; }
	[Property] public Vector3 SlideOffset { get; set; }
	/// <summary>Where a movelinear sits when closed, relative to where it was placed (<c>startposition</c> of the way along).</summary>
	[Property] public Vector3 StartShift { get; set; }
	[Property] public float TargetAngle { get; set; }
	/// <summary>A rotating door's hinge axis in its parent's space.</summary>
	[Property] public Vector3 HingeAxis { get; set; } = Vector3.Up;
	[Property] public bool OpenAway { get; set; }
	[Property] public string LinkedDoor { get; set; }

	[Property] public bool ButtonMoves { get; set; }
	[Property] public Vector3 ButtonDelta { get; set; }
	[Property] public float ButtonTime { get; set; }
	[Property] public bool ButtonAutoReset { get; set; }
	[Property] public float ButtonResetTime { get; set; }

	[Property] public Angles RotateAxis { get; set; } = new( 0, 1, 0 );
	[Property] public float MaxSpeed { get; set; } = 100;
	[Property] public float Friction { get; set; } = 1;
	[Property] public bool StartOn { get; set; }

	protected override void OnStart()
	{
		// Attach first: a door works in its parent's space from the moment its Door starts, as CBaseDoor::Spawn did after parenting.
		if ( !string.IsNullOrEmpty( ParentName ) && FindMover( ParentName ) is { } parent && parent.GameObject != GameObject
			&& GetComponent<Rigidbody>() is null )
		{
			GameObject.SetParent( parent.GameObject, true );
			GameObject.IsStatic = false;
			foreach ( var collider in GetComponentsInChildren<Collider>( true ) )
				collider.Static = false;
		}

		if ( NotSolid )
			foreach ( var collider in GetComponentsInChildren<Collider>( true ) )
				collider.Enabled = false;

		switch ( Kind )
		{
			case MoverKind.Door or MoverKind.RotatingDoor or MoverKind.MoveLinear:
				{
					LocalPosition += StartShift;
					var door = GetOrAddDoor();
					door.Mode = Kind == MoverKind.RotatingDoor ? Door.DoorMode.Rotating : Door.DoorMode.Sliding;
					door.Speed = Speed;
					door.StartOpen = StartOpen;
					door.IsLocked = Locked;
					door.IsUsable = Usable;
					door.AutoClose = AutoClose;
					door.AutoCloseDelay = AutoCloseDelay;
					door.SlideOffset = SlideOffset;
					door.TargetAngle = TargetAngle;
					door.OpenAwayFromPlayer = OpenAway;
					if ( Kind == MoverKind.RotatingDoor && HingeAxis != Vector3.Up )
					{
						var reference = MathF.Abs( HingeAxis.z ) < 0.99f ? Vector3.Up : Vector3.Forward;
						door.Pivot = new GameObject( true, "door pivot" )
						{
							Parent = GameObject.Parent,
							LocalPosition = LocalPosition,
							LocalRotation = Rotation.LookAt( Vector3.Cross( HingeAxis, reference ), HingeAxis )
						};
					}
					if ( !string.IsNullOrEmpty( LinkedDoor ) && FindMover( LinkedDoor ) is { } linked && linked != this )
						door.LinkedDoor = linked.GetOrAddDoor();
					door.Enabled = true;
					break;
				}
			case MoverKind.Button:
				{
					var button = AddComponent<Button>( false );
					button.Mode = Button.ButtonMode.Toggle;
					button.Move = ButtonMoves;
					button.MoveDelta = ButtonDelta;
					button.AnimationTime = ButtonTime;
					button.AutoReset = ButtonAutoReset;
					button.ResetTime = ButtonResetTime;
					button.Enabled = true;
					break;
				}
			case MoverKind.Rotating:
				{
					var rotator = AddComponent<SourceRotator>( false );
					rotator.Axis = RotateAxis;
					rotator.MaxSpeed = MaxSpeed;
					rotator.Friction = Friction;
					rotator.StartOn = StartOn;
					rotator.Enabled = true;
					break;
				}
		}

		if ( StartHidden )
			GetComponent<SourceEntityIO>()?.SetHidden( true );
	}

	/// <summary>The door a <c>linked_door</c> names; when it has not started yet, its Door is made now and configured when it does.</summary>
	private Door GetOrAddDoor() => GetComponent<Door>() ?? AddComponent<Door>( false );

	private SourceMover FindMover( string name )
	{
		foreach ( var io in Scene.GetAllComponents<SourceEntityIO>() )
			if ( string.Equals( io.TargetName, name, StringComparison.OrdinalIgnoreCase ) && io.GetComponent<SourceMover>() is { } mover )
				return mover;
		return null;
	}
}
