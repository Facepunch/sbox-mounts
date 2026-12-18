using System;
using System.Globalization;

namespace Source1.Vtmb;

/// <summary>
/// Brush entities that move: <c>func_door</c>, <c>func_door_rotating</c>, <c>func_button</c>, <c>func_movelinear</c> and
/// <c>func_rotating</c>, worked out as Bloodlines' server spawned them (open-elysium's <c>CBaseDoor</c>, <c>CRotDoor</c>,
/// <c>CBaseButton</c>, <c>CFuncMoveLinear</c>, <c>CFuncRotating</c>). The scene only records it: a <see cref="SourceMover"/>
/// and a <see cref="SourceEntityIO"/> on the object apply the behaviour after the scene loads.
/// </summary>
partial class MapLoader
{
	internal static bool IsMover( string className ) => className is "func_door" or "func_door_rotating" or "func_button"
		or "func_movelinear" or "func_rotating";

	/// <summary>
	/// <c>CBaseEntity::SetMovedir</c>: the entity's <c>angles</c> are its move direction, with yaw -1 for up and -2 for down,
	/// and the entity itself is left unrotated.
	/// </summary>
	private static Vector3 MoveDirection( MapEntity entity )
	{
		var angles = entity.Angles;
		if ( angles.pitch == 0 && angles.roll == 0 && angles.yaw == -1 )
			return Vector3.Up;
		if ( angles.pitch == 0 && angles.roll == 0 && angles.yaw == -2 )
			return Vector3.Down;
		return Rotation.From( angles ).Forward;
	}

	/// <summary>How far a brush travels along <paramref name="direction"/>: its size along it, less two units of bounds padding and the lip.</summary>
	private static float MoveDistance( BspModel model, Vector3 direction, float lip )
	{
		var size = model.Maxs - model.Mins - new Vector3( 2 );
		return MathF.Abs( size.x * direction.x ) + MathF.Abs( size.y * direction.y ) + MathF.Abs( size.z * direction.z ) - lip;
	}

	/// <summary>Records what a moving brush entity does on its built object.</summary>
	private void AddMover( MapEntity entity, string className, GameObject instance, BspModel model )
	{
		var flags = entity.Integer( "spawnflags" );
		var mover = instance.AddComponent<SourceMover>( false );
		mover.ParentName = entity.Get( "parentname" );
		mover.StartHidden = entity.Integer( "StartHidden" ) != 0;
		switch ( className )
		{
			case "func_door" or "func_door_rotating":
				{
					var rotating = className == "func_door_rotating";
					mover.Kind = rotating ? SourceMover.MoverKind.RotatingDoor : SourceMover.MoverKind.Door;
					mover.Speed = entity.Number( "speed" ) is > 0 and var speed ? speed : 100;
					mover.StartOpen = (flags & 1) != 0;
					mover.Locked = (flags & 0x800) != 0;
					// 0x100: use opens. Bloodlines' doors otherwise open by touch or by their outputs' targets.
					mover.Usable = (flags & 0x100) != 0;
					var wait = entity.Number( "wait", 4 );
					mover.AutoClose = wait >= 0 && (flags & 0x20) == 0;
					mover.AutoCloseDelay = Math.Max( 0, wait );
					if ( rotating )
					{
						// CRotDoor: the angle moved is `distance` about local yaw, or roll with flag 0x40, pitch with 0x80,
						// negated by flag 2. Yaw doors swing away from whoever opens them unless one-way (flag 0x10).
						var distance = entity.Number( "distance", 90 );
						mover.TargetAngle = (flags & 2) != 0 ? -distance : distance;
						var axis = (flags & 0x40) != 0 ? instance.LocalRotation.Forward
							: (flags & 0x80) != 0 ? instance.LocalRotation.Left
							: instance.LocalRotation.Up;
						mover.HingeAxis = Vector3.Dot( axis, Vector3.Up ) > 0.999f ? Vector3.Up : axis;
						mover.OpenAway = (flags & 0xc0) == 0 && (flags & 0x10) == 0;
					}
					else
					{
						var direction = MoveDirection( entity );
						mover.SlideOffset = direction * MoveDistance( model, direction, entity.Number( "lip" ) );
					}

					mover.LinkedDoor = entity.Get( "linked_door" );
					break;
				}
			case "func_movelinear":
				{
					// CFuncMoveLinear: `movedistance` along its angles, starting `startposition` of the way along. Open moves
					// to the end, Close back to the start.
					mover.Kind = SourceMover.MoverKind.MoveLinear;
					mover.Speed = entity.Number( "speed" ) is > 0 and var speed ? speed : 100;
					var direction = MoveDirection( entity );
					var distance = entity.Number( "movedistance" );
					if ( distance <= 0 )
						distance = MoveDistance( model, direction, entity.Number( "lip" ) );
					var start = Math.Clamp( entity.Number( "startposition" ), 0, 1 );
					mover.StartShift = -direction * distance * start;
					mover.SlideOffset = direction * distance;
					mover.StartOpen = start >= 1;
					mover.NotSolid = (flags & 8) != 0;
					break;
				}
			case "func_button":
				{
					// CBaseButton: pushed in along its angles by its size less `lip` (4 by default), at `speed` (40);
					// flag 1 keeps it still, and a wait of -1 keeps it in.
					mover.Kind = SourceMover.MoverKind.Button;
					var direction = MoveDirection( entity );
					var lip = entity.Number( "lip" ) is not 0 and var l ? l : 4;
					var distance = MoveDistance( model, direction, lip );
					mover.ButtonMoves = (flags & 1) == 0 && distance >= 1;
					mover.ButtonDelta = mover.ButtonMoves ? direction * distance : Vector3.Zero;
					var speed = entity.Number( "speed" ) is > 0 and var s ? s : 40;
					mover.ButtonTime = mover.ButtonMoves ? distance / speed : 0;
					var wait = entity.Number( "wait" ) is not 0 and var w ? w : 1;
					mover.ButtonAutoReset = wait >= 0;
					mover.ButtonResetTime = Math.Max( 0, wait );
					break;
				}
			case "func_rotating":
				{
					// CFuncRotating: the spin axis is X (roll) with flag 4, Y (pitch) with 8, else Z (yaw), reversed by flag 2.
					mover.Kind = SourceMover.MoverKind.Rotating;
					var axis = (flags & 4) != 0 ? new Angles( 0, 0, 1 ) : (flags & 8) != 0 ? new Angles( 1, 0, 0 ) : new Angles( 0, 1, 0 );
					mover.RotateAxis = (flags & 2) != 0 ? axis * -1 : axis;
					mover.MaxSpeed = MathF.Abs( entity.Number( "maxspeed" ) ) is > 0 and var max ? max : 100;
					mover.Friction = entity.Number( "fanfriction" ) is not 0 and var friction ? friction / 100 : 1;
					mover.StartOn = (flags & 1) != 0;
					mover.NotSolid = (flags & 0x40) != 0;
					break;
				}
		}

		mover.Enabled = true;
		AddEntityIO( entity, instance );
	}

	/// <summary>Gives an entity object its name and outputs.</summary>
	private static void AddEntityIO( MapEntity entity, GameObject instance )
	{
		var io = instance.AddComponent<SourceEntityIO>( false );
		io.TargetName = entity.Get( "targetname" );
		foreach ( var (key, value) in entity.KeyValues )
		{
			if ( !key.StartsWith( "On", StringComparison.OrdinalIgnoreCase ) || string.IsNullOrEmpty( value ) )
				continue;
			var parts = value.Split( value.Contains( '\x1b' ) ? '\x1b' : ',' );
			if ( parts.Length < 2 || string.IsNullOrWhiteSpace( parts[0] ) )
				continue;
			float.TryParse( parts.Length > 3 ? parts[3] : "", NumberStyles.Float, CultureInfo.InvariantCulture, out var delay );
			if ( !int.TryParse( parts.Length > 4 ? parts[4] : "", NumberStyles.Integer, CultureInfo.InvariantCulture, out var times ) || times == 0 )
				times = -1;
			io.Connections.Add( new SourceEntityIO.Connection
			{
				Output = key,
				Target = parts[0].Trim(),
				Input = parts[1].Length > 0 ? parts[1].Trim() : "Use",
				Parameter = parts.Length > 2 ? parts[2] : "",
				Delay = float.IsFinite( delay ) ? Math.Max( 0, delay ) : 0,
				Times = times
			} );
		}

		io.Enabled = true;
	}

	/// <summary>An entity prop or brush that rides a mover gets a <see cref="SourceMover"/> naming it, attached at runtime.</summary>
	private void AddParentLink( MapEntity entity, GameObject instance )
	{
		if ( skybox || instance.GetComponent<SourceMover>() is not null || entity.Get( "parentname" ) is not { Length: > 0 } parent )
			return;
		var link = instance.AddComponent<SourceMover>( false );
		link.ParentName = parent;
		link.Enabled = true;
	}
}
