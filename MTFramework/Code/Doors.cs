using System;
using System.Collections.Generic;
using System.Linq;
using DeadRising.Formats.Models;
using Sandbox;

namespace DeadRising.Mount;

/// <summary>
/// One of the game's doors between areas (see <see cref="AreaDoors"/>). Walk into a zone, or press Use in a door's
/// trigger, to go where it leads: within this section the player is moved there; to another section, that section's
/// scene loads behind a loading screen, as the game does, and <see cref="SectionArrival"/> puts the player at the door's
/// far side. Zones fire on the way in only, so landing inside the way back doesn't send the player straight back.
/// </summary>
public sealed class SectionDoor : Component
{
	[Property] public string To { get; set; }
	/// <summary>The section scene to load; empty when <see cref="To"/> is in this scene.</summary>
	[Property] public string TargetScene { get; set; }
	[Property] public Vector3 Centre { get; set; }
	[Property] public float HalfX { get; set; }
	[Property] public float HalfY { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public bool ByButton { get; set; }
	[Property] public Vector3 ArrivePosition { get; set; }
	[Property] public float ArriveYaw { get; set; }

	readonly Dictionary<Guid, bool> _wasInside = new();   // per player; unknown until seen, as one may already stand inside
	DoorZone _zone;

	internal void Forget() => _wasInside.Clear();

	protected override void OnStart()
	{
		_zone = new DoorZone( new( Centre.x, Centre.y, Centre.z ), HalfX, HalfY, Radius );
		// Reach down to the first floor under the trigger: some (the tunnel exits) float a storey above where they're walked into.
		var down = Scene.Trace.Ray( Centre + Vector3.Up * 4, Centre + Vector3.Down * 1000 ).Run();
		if ( down.Hit ) _zone = _zone with { Floor = down.EndPosition.z };
	}

	protected override void OnUpdate()
	{
		foreach ( var player in SectionTravel.Players( Scene ) )
		{
			var p = player.WorldPosition;
			var inside = _zone.Contains( new( p.x, p.y, p.z ) );
			var seen = _wasInside.TryGetValue( player.GameObject.Id, out var was );
			_wasInside[player.GameObject.Id] = inside;
			if ( !inside ) continue;
			var go = ByButton ? Input.Pressed( string.IsNullOrEmpty( player.UseButton ) ? "use" : player.UseButton ) : seen && !was;
			if ( go ) { SectionTravel.Go( this, player ); return; }
		}
	}
}

/// <summary>Sits on a section's spawn point: after a door loads the section, moves the spawn (and then the player) to the door's far side.</summary>
public sealed class SectionArrival : Component
{
	RealTimeSince _awake;

	protected override void OnAwake()
	{
		_awake = 0;
		if ( SectionTravel.Pending is not { } a ) return;
		WorldPosition = a.At;
		WorldRotation = Rotation.FromYaw( a.Yaw );
	}

	protected override void OnUpdate()
	{
		if ( SectionTravel.Pending is not { } a ) return;
		if ( _awake > 60 ) { SectionTravel.Pending = null; return; }   // no player came
		var players = SectionTravel.Players( Scene ).ToList();
		if ( players.Count == 0 ) return;
		foreach ( var player in players ) SectionTravel.Place( player, a.At, a.Yaw );
		SectionTravel.Pending = null;
	}
}

static class SectionTravel
{
	/// <summary>Where the player lands in the section being loaded.</summary>
	internal static (Vector3 At, float Yaw)? Pending;

	/// <summary>The players this machine controls (in a networked game, only the host changes scenes).</summary>
	internal static IEnumerable<PlayerController> Players( Scene scene ) => scene.GetAllComponents<PlayerController>().Where( p => !p.IsProxy );

	internal static void Go( SectionDoor door, PlayerController player )
	{
		if ( string.IsNullOrEmpty( door.TargetScene ) )
		{
			Place( player, door.ArrivePosition, door.ArriveYaw );
			foreach ( var d in door.Scene.GetAllComponents<SectionDoor>() ) d.Forget();
			return;
		}
		var options = new SceneLoadOptions { ShowLoadingScreen = true };
		if ( !options.SetScene( door.TargetScene ) )
		{
			Log.Warning( $"Dead Rising: no scene {door.TargetScene} for the door to {door.To}" );
			return;
		}
		Pending = (door.ArrivePosition, door.ArriveYaw);
		Log.Info( $"Dead Rising: to {door.To} ({door.TargetScene})" );
		if ( !Game.ChangeScene( options ) ) Pending = null;
	}

	internal static void Place( PlayerController player, Vector3 at, float yaw )
	{
		player.WorldPosition = at;
		player.EyeAngles = new Angles( 0, yaw, 0 );
	}
}
