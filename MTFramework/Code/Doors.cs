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
public sealed class SectionDoor : Component, Component.IPressable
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

	internal void Forget( Guid player ) => _wasInside.Remove( player );

	protected override void OnStart()
	{
		_zone = new DoorZone( new( Centre.x, Centre.y, Centre.z ), HalfX, HalfY, Radius );
		// Reach down to the first floor under the trigger: some (the tunnel exits) float a storey above where they're walked into.
		var down = Scene.Trace.Ray( Centre + Vector3.Up * 4, Centre + Vector3.Down * 1000 ).Run();
		if ( down.Hit ) _zone = _zone with { Floor = down.EndPosition.z };
	}

	// Show and use the same exit even if several trigger volumes overlap.
	SectionDoor NearestButton( Vector3 p )
	{
		SectionDoor closest = null;
		float best = float.PositiveInfinity;
		foreach ( var door in Scene.GetAllComponents<SectionDoor>() )
		{
			if ( !door.ByButton || !door.Active ) continue;
			float score = door._zone.PressDistanceSquared( new( p.x, p.y, p.z ) );
			if ( score >= best ) continue;
			closest = door;
			best = score;
		}
		return closest;
	}

	public bool CanPress( Component.IPressable.Event e ) =>
		ByButton && e.Source is PlayerController player && !player.IsProxy && NearestButton( player.WorldPosition ) == this;

	internal static string Binding( PlayerController player ) => string.IsNullOrEmpty( player.UseButton ) ? "use" : player.UseButton;

	public bool Press( Component.IPressable.Event e )
	{
		if ( !CanPress( e ) ) return false;
		SectionTravel.Go( this, (PlayerController)e.Source );
		return true;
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
			if ( ByButton && NearestButton( p ) != this ) continue;
			if ( ByButton ) DebugOverlay.ScreenText( new Vector2( Screen.Width * 0.5f, Screen.Height * 0.74f ),
				$"Use  ·  {To}", 18, TextFlag.CenterTop, Color.White, 0 );
			var go = ByButton ? Input.Pressed( Binding( player ) ) : seen && !was;
			if ( go ) { SectionTravel.Go( this, player ); return; }
		}
	}
}

/// <summary>Sits on a section's spawn point: after a door loads the section, moves the spawn (and then the player) to the door's far side.</summary>
public sealed class SectionArrival : Component
{
	[Property] public string Section { get; set; }
	[Property] public List<Vector3> Requested { get; set; } = new();
	[Property] public List<Vector3> Supported { get; set; } = new();
	bool _arriving;

	// At a doorway the default near plane can cut through the leaf or
	// frame. Restore the previous value if this scene releases the camera.
	const float NearLimit = 2;
	CameraComponent _camera;
	float _originalNear;

	protected override void OnPreRender()
	{
		var camera = Scene.Camera;
		if ( camera != _camera )
		{
			ReleaseCamera();
			_camera = camera;
		}
		if ( !camera.IsValid() || camera.ZNear <= NearLimit ) return;
		_originalNear = camera.ZNear;
		camera.ZNear = NearLimit;
	}

	void ReleaseCamera()
	{
		if ( _camera.IsValid() && _camera.ZNear == NearLimit && _originalNear > NearLimit )
			_camera.ZNear = _originalNear;
		_camera = null;
		_originalNear = 0;
	}

	protected override void OnDisabled() => ReleaseCamera();

	protected override void OnAwake()
	{
		if ( Scene.IsEditor || SectionTravel.Pending is not { } a || a.Section != Section ) return;
		_arriving = true;
		int index = Requested.FindIndex( point => point.Distance( a.At ) < 0.5f );
		WorldPosition = index >= 0 && index < Supported.Count ? Supported[index] : a.At;
		WorldRotation = Rotation.FromYaw( a.Yaw );
	}

	protected override void OnUpdate()
	{
		if ( !_arriving || SectionTravel.Pending is not { } a || a.Section != Section ) return;
		var players = SectionTravel.Players( Scene ).ToList();
		if ( players.Count == 0 ) return;
		_arriving = false;
		foreach ( var player in players )
		{
			SectionTravel.Place( player, WorldPosition, a.Yaw );
			foreach ( var door in Scene.GetAllComponents<SectionDoor>() ) door.Forget( player.GameObject.Id );
		}
		Log.Info( $"Mall arrived {Section} at {WorldPosition}" );
		SectionTravel.Pending = null;
	}
}

static class SectionTravel
{
	/// <summary>Where the player lands in the section being loaded.</summary>
	static (string Section, Vector3 At, float Yaw)? _pending;
	static RealTimeSince _requested;
	internal static (string Section, Vector3 At, float Yaw)? Pending
	{
		get => _requested < 120 ? _pending : null;
		set { _pending = value; _requested = 0; }
	}

	/// <summary>The players this machine controls (in a networked game, only the host changes scenes).</summary>
	internal static IEnumerable<PlayerController> Players( Scene scene ) => scene.GetAllComponents<PlayerController>().Where( p => !p.IsProxy );

	internal static void Go( SectionDoor door, PlayerController player )
	{
		if ( Pending is not null ) return;
		// One press must not also open the return door later this frame.
		if ( door.ByButton ) Input.Clear( SectionDoor.Binding( player ) );
		if ( string.IsNullOrEmpty( door.TargetScene ) )
		{
			foreach ( var view in door.Scene.GetAllComponents<WarehouseView>() ) view.Enter( player, door.To );
			Place( player, door.ArrivePosition, door.ArriveYaw );
			foreach ( var d in door.Scene.GetAllComponents<SectionDoor>() ) d.Forget( player.GameObject.Id );
			return;
		}
		if ( !Networking.IsHost ) return;
		var options = new SceneLoadOptions { ShowLoadingScreen = true };
		if ( !options.SetScene( door.TargetScene ) )
		{
			Log.Warning( $"Dead Rising: no scene {door.TargetScene} for the door to {door.To}" );
			return;
		}
		Pending = (AreaDoors.SectionOf( door.To ), door.ArrivePosition, door.ArriveYaw);
		Log.Info( $"Dead Rising: to {door.To} ({door.TargetScene})" );
		if ( !Game.ChangeScene( options ) ) Pending = null;
	}

	internal static void Place( PlayerController player, Vector3 at, float yaw )
	{
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		player.WishVelocity = Vector3.Zero;
		player.WorldPosition = at;
		player.GameObject.Transform.ClearInterpolation();
		player.EyeAngles = new Angles( 0, yaw, 0 );
	}
}
