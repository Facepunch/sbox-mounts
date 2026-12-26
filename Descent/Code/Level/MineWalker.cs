using System;
using Sandbox.Movement;
using Point = Descent.RetailMine.Point;

namespace Descent;

public sealed partial class PyroGX
{
	internal PlayerController FootPlayer;
	internal int FootSegment = -1;
	internal Point FootPoint;
	[Sync( SyncFlags.FromHost )] internal PlayerController ExitWalker { get; set; }
	[Sync( SyncFlags.FromHost )] internal int OutsidePortal { get; private set; }
	[Sync( SyncFlags.FromHost )] internal Vector3 Feet { get; set; }
	[Sync( SyncFlags.FromHost )] internal Rotation Facing { get; set; }
	[Sync( SyncFlags.FromHost )] internal bool Tumbling { get; set; }
	internal bool LocalWalker => ExitWalker.IsValid() && !ExitWalker.IsProxy;
}

public sealed partial class DescentLevel : ICameraModifier
{
	Vector3 _rock;
	PyroGX _viewShip;
	SkinnedModelRenderer _runner;
	PlayerController _walker;
	bool _controls, _addedExclusion;
	CameraComponent _walkCamera;
	PointLight _fill;
	Rotation _runAxis;

	int _shakeSegment = -1;

	// Only test the displacement of the assigned player while their seat is
	// empty. Use the same traversed segment list as OBJECT.C, never proximity.
	void WatchExit( PyroGX ship )
	{
		if ( !ship.IsValid() || ship.FinishState != 0 ) return;
		PlayerController player = null;
		if ( ship.FootPlayer.IsValid() && ship.FootPlayer.Active && ship.FootPlayer.Mode is not SitMoveMode &&
			!ship.PilotDying && !ship.GetOccupant().IsValid() ) player = ship.FootPlayer;
		else if ( !ship.PilotDying && !ship.GetOccupant().IsValid() )
			foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !pc.Active || pc.Mode is SitMoveMode ) continue;
				if ( ship.AssignedPilot == Connection.Local ? pc.IsProxy : pc.Network.Owner != ship.AssignedPilot ) continue;
				player = pc;
				break;
			}
		if ( !player.IsValid() || player != ship.FootPlayer ) { ship.FootPlayer = player; ship.FootSegment = -1; }
		if ( !player.IsValid() ) return;
		var point = LocalPoint( player.WorldPosition + Vector3.Up * (player.BodyHeight / 2) );
		if ( ship.FootSegment >= 0 && point == ship.FootPoint ) return;
		int prev = ship.FootSegment;
		var from = ship.FootPoint;
		ship.FootPoint = point;
		int segment = ship.FootSegment = Mine.FindSegment( point, prev );
		if ( prev < 0 || segment < 0 || prev == segment || ship.Shields < 0 ) return;
		Span<int> path = stackalloc int[100];
		var hit = Mine.Sweep( Walls, prev, from, point, 0, path );
		if ( hit.Blocked || hit.Segment != segment ) return;
		for ( int k = 1; k < hit.Count; k++ )
			for ( int side = 0; side < 6; side++ )
			{
				var face = Mine.GetSide( path[k - 1], side );
				if ( face.Child != path[k] || face.Wall < 0 ) continue;
				int trigger = Mine.Walls.Span[face.Wall].Trigger;
				if ( trigger < 0 || (_triggers[trigger].Flags & (8 | 256)) == 0 ) continue;
				ship.ExitWalker = player;
				Cross( face.Wall, ship, segment, point - from );
				return;
			}
	}

	void ClearWalk()
	{
		if ( _walker.IsValid() ) _walker.UseInputControls = _controls;
		if ( _addedExclusion && _walkCamera.IsValid() ) _walkCamera.RenderExcludeTags.Remove( "firstperson" );
		_walkCamera = null;
		_addedExclusion = false;
		_fill = null;
		_walker = null;
		_viewShip = null;
		_rock = default;
		_shakeSegment = -1;
		if ( _runner.IsValid() ) _runner.GameObject.Destroy();
		_runner = null;
	}

	internal void WalkerPose( PyroGX ship, MineEscape run )
	{
		if ( run.Landed ) return;
		var pose = run.Pilot;
		bool outside = run.Phase is EscapePhase.Outside or EscapePhase.Finished;
		var axis = outside ? run.Exit : pose.Orientation;
		var rotation = WorldRotation * Rotation.LookAt( axis.Forward.Direction, axis.Up.Direction );
		int segment = outside ? run.Path.Last : pose.Segment;
		int floor = 0;
		for ( int i = 1; i < 6; i++ )
			if ( Inward( segment, i ).Dot( rotation.Up ) > Inward( segment, floor ).Dot( rotation.Up ) ) floor = i;
		var normal = Inward( segment, floor );
		var pos = WorldTransform.PointToWorld( pose.Position.Position );
		pos += normal * (SideCenter( segment, floor ) - pos).Dot( normal );
		float t = run.FallingTicks / (float)MineClock.Hz;
		if ( t > 0 )
		{
			// Cinematic only. Rotate about the body center as the floor runs out.
			var center = pos + rotation.Up * (36 - 400 * t * t);
			rotation *= Rotation.From( 540 * t, 0, 120 * t );
			if ( TerrainContact( run, ref center, ref rotation ) ) run.Landed = true;
			pos = center - rotation.Up * 36;
		}
		ship.Feet = pos;
		ship.Facing = rotation;
		ship.Tumbling = t > 0;

	}

	// Sample the same two triangles used by BuildLandscape. No physics
	// body, gameplay collision, damage, or new terrain data for this gag.
	bool TerrainContact( MineEscape run, ref Vector3 center, ref Rotation rotation )
	{
		var local = WorldTransform.PointToLocal( center ) - run.Ground.Position;
		var right = run.Surface.Right.Direction;
		var forward = run.Surface.Forward.Direction;
		var up = run.Surface.Up.Direction;
		float x = local.Dot( right ) / 400 + Exterior.ExitJ;
		float y = local.Dot( forward ) / 400 + Exterior.ExitI;
		if ( x < 0 || y < 0 || x >= 15 || y >= 15 ) return false;
		int k = (int)x * 16 + (int)y;
		x -= (int)x;
		y -= (int)y;
		var h = Exterior.Heights.Span;
		float height, dx, dy;
		if ( x + y <= 1 )
		{
			dx = h[k + 16] - h[k]; dy = h[k + 1] - h[k];
			height = h[k] + dx * x + dy * y;
		}
		else
		{
			dx = h[k + 17] - h[k + 1]; dy = h[k + 17] - h[k + 16];
			height = h[k + 17] + dx * (x - 1) + dy * (y - 1);
		}
		var normal = WorldRotation * (up - right * (dx / 40) - forward * (dy / 40)).Normal;
		float distance = (local.Dot( up ) - height * PolyModelLoader.UnitScale) * normal.Dot( WorldRotation * up );
		if ( distance > 12 + 24 * MathF.Abs( rotation.Up.Dot( normal ) ) ) return false;
		center += normal * (12 - distance);
		rotation = Rotation.LookAt( -normal, WorldRotation * run.Exit.Forward.Direction );
		return true;
	}

	void DrawWalker( PyroGX ship )
	{
		var pc = ship.ExitWalker;
		if ( !pc.IsValid() || Application.IsHeadless ) return;
		if ( !_runner.IsValid() )
		{
			var source = pc.Renderer;
			if ( !source.IsValid() || !source.Model.IsValid() ) return;
			_walker = pc;
			_controls = pc.UseInputControls;
			pc.UseInputControls = false;
			var go = Child( "Escape runner" );
			go.Tags.Add( OutsideTag );
			_runner = go.AddComponent<SkinnedModelRenderer>();
			_runner.CopyFrom( source );
			_runner.UseAnimGraph = true;
			_runner.Animation.Graph = source.Animation.Graph;
			foreach ( var child in source.GameObject.Children )
			{
				if ( !child.Tags.Has( "clothing" ) ) continue;
				foreach ( var part in child.Components.GetAll<SkinnedModelRenderer>() )
				{
					var cloth = new GameObject( go, true, child.Name );
					cloth.Tags.Add( OutsideTag );
					var item = cloth.AddComponent<SkinnedModelRenderer>();
					item.CopyFrom( part );
					item.BoneMergeTarget = _runner;
				}
			}
		}
		_runner.WorldPosition = ship.Feet;
		_runner.WorldRotation = ship.Facing;
		if ( !ship.Tumbling ) _runAxis = ship.Facing;
		if ( _landscape.IsValid() )
		{
			if ( !_fill.IsValid() )
			{
				var light = new GameObject( _runner.GameObject, true, "Exterior actor light" );
				light.Tags.Add( OutsideTag );
				_fill = light.AddComponent<PointLight>();
				_fill.Shadows = false;
				_fill.Radius = 180;
				_fill.LightColor = Color.White;
			}
			_fill.WorldPosition = ship.Feet + ship.Facing.Up * 36 + _runAxis.Forward * 60 + _runAxis.Up * 45;
		}
		_runner.Animation.Parameters.TrySet( "wish_groundspeed", 500f );
		_runner.Animation.Parameters.TrySet( "wish_x", 500f );
		_runner.Animation.Parameters.TrySet( "move_x", 500f );
		_runner.Animation.Parameters.TrySet( "b_grounded", !ship.Tumbling );
	}

	internal void RoundView( PyroGX ship )
	{
		_viewShip = ship;
		// Round exits have their own pose per pilot. Only the walker renders this copy.
		if ( ship.LocalWalker ) DrawWalker( ship );

		if ( ship.OutsidePortal == 0 || Mine == null ) return;
		if ( !_landscape.IsValid() )
		{
			Exterior ??= GameMount.Current.ReadExterior( LevelNumber, TotalChaos );
			if ( Exterior == null ) return;
			int key = (Math.Abs( ship.OutsidePortal ) - 1) & 65535;
			var path = new RetailMine.Tunnel( 0, Math.Abs( ship.OutsidePortal ) >> 16, 0, key / 6, key % 6 );
			ShowExterior( new MineEscape( Mine, path, Exterior ), ship.LocalWalker ? null : ship.GameObject, false );
		}
		if ( !ship.LocalWalker && ship.OutsidePortal < 0 && !_outside && _exitModel.IsValid() )
		{
			_outside = true;
			_exitModel.Model = ExitModel( true );
			int key = (-ship.OutsidePortal - 1) & 65535;
			ExitBlast( SideCenter( key / 6, key % 6 ) );
		}
	}

	int ICameraModifier.CameraOrder => 55;
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( camera != Scene.Camera || Mine == null || !Standalone || _page != null ) return;
		var ship = _escape?.Walking == true ? _escapingShip : _viewShip;
		if ( ship.IsValid() && ship.LocalWalker )
		{
			if ( camera != _walkCamera )
			{
				if ( _addedExclusion && _walkCamera.IsValid() ) _walkCamera.RenderExcludeTags.Remove( "firstperson" );
				_walkCamera = camera;
				_addedExclusion = !camera.RenderExcludeTags.Has( "firstperson" );
			}
			camera.RenderExcludeTags.Add( "firstperson" );
			if ( !TryGetExitView( out _, out var eye ) ) eye = new( ship.ExitEye, ship.ExitRotation );
			var focus = ship.Feet + ship.Facing.Up * 36;
			var position = eye.Position;
			if ( !ship.Tumbling && eye.Rotation.Forward.Dot( ship.Facing.Forward ) > 0 )
			{
				var target = focus - ship.Facing.Forward * 118 + ship.Facing.Up * 32;
				var trace = Scene.Trace.Ray( focus, target ).WithTag( "descent_surface" ).Run();
				position = trace.Hit ? trace.EndPosition + ship.Facing.Forward * 6 : target;
			}
			if ( _landscape.IsValid() )
			{
				// Hold the horizon steady through the forward somersault.
				var axis = _runAxis;
				position = focus + axis.Forward * 120 + axis.Up * 55 + axis.Right * 56;
			}
			view.Position = position;
			view.Rotation = Rotation.LookAt( focus - position, _landscape.IsValid() ? _runAxis.Up : eye.Rotation.Up );
			return;
		}
		if ( !ReactorDestroyed || _elapsed <= 0 || Result != null || _viewShip.IsValid() ) return;
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( pc.IsProxy || !pc.Active || pc.Mode is SitMoveMode ) continue;
			_shakeSegment = FindSegment( pc.EyeTransform.Position, _shakeSegment );
			if ( _shakeSegment >= 0 ) view.Rotation *= Rotation.From( _rock.x * 360 / MineClock.Hz, 0, _rock.z * 360 / MineClock.Hz );
			break;
		}
	}
}
