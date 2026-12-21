using System;
using Door = Sandbox.Mapping.Door;
using Button = Sandbox.Mapping.Button;

namespace Quake;

partial class MapBuilder
{
	private static readonly Dictionary<int, (string Move, string Stop)> DoorSounds = new()
	{
		[1] = ("sound/doors/doormv1.wav", "sound/doors/drclos4.wav"),
		[2] = ("sound/doors/hydro1.wav", "sound/doors/hydro2.wav"),
		[3] = ("sound/doors/stndr1.wav", "sound/doors/stndr2.wav"),
		[4] = ("sound/doors/ddoor1.wav", "sound/doors/ddoor2.wav"),
	};

	private static readonly Dictionary<int, string> ButtonSounds = new()
	{
		[0] = "sound/buttons/airbut1.wav",
		[1] = "sound/buttons/switch21.wav",
		[2] = "sound/buttons/switch02.wav",
		[3] = "sound/buttons/switch04.wav",
	};

	private readonly record struct PendingDoor( Door Door, BBox Bounds, bool DontLink, KeyRing.KeyColor Key, bool Automatic, bool Toggle, string Name );

	private (string Message, string Locked, string Unlock) KeyFeedback( int worldType, KeyRing.KeyColor key )
	{
		var (set, name) = worldType switch { 1 => ("rune", "runekey"), 2 => ("base", "keycard"), _ => ("med", "key") };
		var color = key.HasFlag( KeyRing.KeyColor.Gold ) ? "gold" : "silver";
		return ($"You need the {color} {name}", Host.AssetPath( PakDir, $"sound/doors/{set}try.wav", "vsnd" ),
			Host.AssetPath( PakDir, $"sound/doors/{set}use.wav", "vsnd" ));
	}

	private void LinkDoors( List<PendingDoor> doors, int worldType )
	{

		var visited = new bool[doors.Count];
		var queue = new Queue<int>();
		var group = new List<PendingDoor>();

		for ( var i = 0; i < doors.Count; i++ )
		{
			if ( visited[i] )
				continue;

			group.Clear();
			queue.Enqueue( i );
			visited[i] = true;

			while ( queue.Count > 0 )
			{
				var current = queue.Dequeue();
				group.Add( doors[current] );
				if ( doors[current].DontLink ) continue;

				for ( var j = 0; j < doors.Count; j++ )
				{
					if ( visited[j] || doors[j].DontLink || !BoundsTouch( doors[current].Bounds, doors[j].Bounds ) )
						continue;

					visited[j] = true;
					queue.Enqueue( j );
				}
			}

			var master = group[0];
			if ( group.All( member => member.Automatic ) )
			{
				var bounds = master.Bounds;
				foreach ( var member in group )
				{
					bounds = bounds.AddBBox( member.Bounds );
					member.Door.AutoClose = false;
				}
				var zone = new GameObject( true, "Door approach" ) { WorldPosition = bounds.Center };
				var hull = zone.AddComponent<BoxCollider>();
				hull.IsTrigger = true;
				hull.Scale = bounds.Size + new Vector3( 120, 120, 16 );
				var field = zone.AddComponent<DoorField>();
				field.Door = master.Door;
				field.Field = hull;
				field.Wait = master.Door.AutoCloseDelay;
				field.Toggle = master.Toggle;
			}
			var required = KeyRing.KeyColor.None;
			foreach ( var member in group ) required |= member.Key;
			var hasLock = copperCampaign && group.Any( member => copperLockNames.Contains( member.Name ) );
			Mods.Copper.DoorLock[] locks = hasLock ? new Mods.Copper.DoorLock[group.Count] : null;
			for ( var j = 0; j < group.Count; j++ )
			{
				var member = group[j];
				if ( group.Count > 1 ) member.Door.LinkedDoor = group[(j + 1) % group.Count].Door;
				if ( hasLock )
				{
					var gateLock = member.Door.GameObject.AddComponent<Mods.Copper.DoorLock>();
					gateLock.Door = member.Door;
					gateLock.Toggle = member.Toggle;
					locks[j] = gateLock;
					if ( !string.IsNullOrEmpty( member.Name ) )
					{
						var targets = inputs[member.Name];
						int input = targets.FindIndex( target => target.Target == member.Door );
						targets[input] = (gateLock, nameof( gateLock.Activate ), true);
					}
				}
				if ( required == KeyRing.KeyColor.None ) continue;
				member.Door.IsLocked = true;
				member.Door.AutoClose = false;
				var contact = new GameObject( member.Door.GameObject, true, "Key contact" );
				var hull = contact.AddComponent<BoxCollider>();
				hull.IsTrigger = true;
				// Let a player resting against the solid brush touch the lock.
				hull.Scale = member.Bounds.Grow( 1 ).Size;
				var gate = contact.AddComponent<KeyDoor>();
				gate.Horde = horde;
				gate.Door = member.Door;
				gate.ExternalLock = locks?[j];
				gate.CopperKeys = copperDifficulty?.Keys;
				gate.Requires = required;
				(gate.Message, gate.LockedSound, gate.UnlockSound) = KeyFeedback( worldType, required );
			}
			if ( hasLock )
				foreach ( var gateLock in locks ) gateLock.Leaves = locks;
		}
	}

	private static bool BoundsTouch( BBox a, BBox b )
	{
		return a.Mins.x <= b.Maxs.x && a.Maxs.x >= b.Mins.x
			&& a.Mins.y <= b.Maxs.y && a.Maxs.y >= b.Mins.y
			&& a.Mins.z <= b.Maxs.z && a.Maxs.z >= b.Mins.z;
	}

	private void AddDoor( GameObject go, BSP.Entity entity, Quake.BSP.Model model )
	{
		go.NetworkMode = NetworkMode.Object;
		var door = go.AddComponent<Door>();
		door.Mode = Door.DoorMode.Sliding;
		door.AnimationCurve = Curve.Linear;
		door.SlideOffset = MoveDistance( entity, model, 8f );
		door.Speed = entity.GetFloat( "speed", 100f );
		door.IsUsable = false;

		var wait = entity.GetFloat( "wait", 3f );
		door.AutoClose = wait >= 0f;
		door.AutoCloseDelay = wait;

		var spawnflags = entity.SpawnFlags;
		// Quake swaps both endpoints, so the displaced position becomes the door's resting position.
		if ( (spawnflags & 1) != 0 )
		{
			go.LocalPosition += door.SlideOffset;
			door.SlideOffset = -door.SlideOffset;
		}
		if ( entity.GetString( "target" ) == "lightning" ) electrodes.Add( door );

		if ( DoorSounds.TryGetValue( entity.GetInt( "sounds" ), out var sounds ) )
		{
			var move = BuildSoundEvent( sounds.Move );
			var stop = BuildSoundEvent( sounds.Stop );

			door.OpenSound = move;
			door.CloseSound = move;
			door.OpenFinishedSound = stop;
			door.CloseFinishedSound = stop;
		}

		// BSP submodel bounds are inset one unit on each side.
		var bounds = new BBox( entity.Position + model.Mins, entity.Position + model.Maxs ).Grow( 1f );
		var key = (spawnflags & 8) != 0 ? KeyRing.KeyColor.Gold : (spawnflags & 16) != 0 ? KeyRing.KeyColor.Silver : KeyRing.KeyColor.None;
		bool dontLink = (spawnflags & 4) != 0;
		bool toggle = (spawnflags & 32) != 0;
		if ( toggle ) door.AutoClose = false;
		var health = entity.GetFloat( "health" );
		if ( health > 0 )
		{
			var target = go.AddComponent<ShootableDoor>();
			target.Door = door;
			target.Threshold = health;
		}
		bool automatic = key == KeyRing.KeyColor.None && health <= 0 &&
			((!dontLink && string.IsNullOrEmpty( entity.TargetName )) || (!toggle && copperLockOnlyNames.Contains( entity.TargetName )));
		_doors.Add( new PendingDoor( door, bounds, dontLink, key, automatic, toggle, entity.TargetName ) );
		Wire( entity, action => door.OnOpen = action );
		if ( resetNames.Contains( entity.TargetName ) && (spawnflags & 64) == 0 ) AddDoorReset( entity, door );
		RegisterInput( entity.TargetName, door, toggle ? nameof( door.Toggle ) : nameof( door.Open ), passUser: true );
	}

	private void AddButton( GameObject go, BSP.Entity entity, Quake.BSP.Model model )
	{
		go.NetworkMode = NetworkMode.Object;
		if ( entity.TypeName == "func_button" && copperLockNames.Contains( entity.TargetName ) )
		{
			AddCopperLockableButton( go, entity, model );
			return;
		}
		bool axeOnly = entity.TypeName == "func_axe_button";
		var health = axeOnly ? 1 : entity.GetFloat( "health" );
		// A shootable button keeps its pressable motor off the collision hierarchy.
		var motor = health > 0 ? new GameObject( go, true, "Motor" ) : go;
		var button = motor.AddComponent<Button>();
		button.MoveTarget = go;
		if ( health > 0 )
		{
			var target = axeOnly ? go.AddComponent<Mods.Mg3.AxeButton>() : go.AddComponent<ShootableButton>();
			if ( target is Mods.Mg3.AxeButton axe ) axe.Silent = (entity.SpawnFlags & 1) != 0;
			target.Button = button;
			target.Threshold = health;
		}
		else
		{
			var field = new GameObject( go, true, "Contact" );
			var trigger = field.AddComponent<BoxCollider>();
			trigger.IsTrigger = true;
			trigger.Scale = model.Maxs - model.Mins + Vector3.One * 4;
			field.AddComponent<ButtonContact>().Button = button;
		}
		RegisterInput( entity.TargetName, button, nameof( button.TurnOn ), passUser: true );
		button.Mode = Button.ButtonMode.Toggle;
		button.Move = true;
		button.MoveDelta = MoveDistance( entity, model, 4f );
		if ( go.GetComponent<ModelRenderer>() is { Model.MaterialGroupCount: >= 2 } renderer )
		{
			var appearance = go.AddComponent<ButtonAppearance>();
			appearance.Button = button;
			appearance.Renderer = renderer;
			appearance.PressedPosition = go.LocalPosition + go.LocalRotation * button.MoveDelta;
		}

		var speed = entity.GetFloat( "speed" );
		if ( speed == 0f ) speed = 40f;
		button.AnimationTime = MathF.Max( button.MoveDelta.Length / MathF.Max( speed, 1f ), 0.05f );

		var wait = entity.GetFloat( "wait" );
		if ( wait == 0f ) wait = 1f;
		button.AutoReset = wait >= 0f;
		if ( button.AutoReset )
			button.ResetTime = button.AnimationTime + wait;

		if ( ButtonSounds.TryGetValue( entity.GetInt( "sounds" ), out var wav ) )
			button.OnSound = BuildSoundEvent( wav );

		Wire( entity, action => button.OnTurnedOn = action, button.AnimationTime );
		if ( entity.TypeName == "mge2m2_electrode_button" ) WireElectrodeButton( button, entity.GetInt( "cnt" ) );
		if ( entity.TypeName == "func_elvtr_button" ) WireElevatorButton( button, entity, go.WorldPosition.z + button.MoveDelta.z );
	}

	private Vector3 MoveDistance( BSP.Entity entity, Quake.BSP.Model model, float lipDefault )
	{
		var travel = entity.GetVector( "movedir" );
		if ( travel != Vector3.Zero ) return travel;
		var dir = MoveDirection( entity );
		if ( copperCampaign )
		{
			float distanceOverride = entity.GetFloat( "distance" );
			if ( distanceOverride != 0 ) return distanceOverride == -1 ? Vector3.Zero : dir * distanceOverride;
		}
		var size = model.Maxs - model.Mins;
		var lip = entity.GetFloat( "lip" );
		if ( lip == 0f ) lip = lipDefault;
		var distance = MathF.Max( MathF.Abs( Vector3.Dot( dir, size ) ) - lip, 0f );
		return dir * distance;
	}

	private static Vector3 MoveDirection( BSP.Entity entity ) => entity.Angles switch
	{
		{ pitch: 0, yaw: -1, roll: 0 } => Vector3.Up,
		{ pitch: 0, yaw: -2, roll: 0 } => Vector3.Down,
		_ => entity.Rotation.Forward
	};
}
