using System;

namespace Descent;

public partial class GameMount
{
	internal static string LevelFile( int number, bool chaos = false ) =>
		chaos ? $"chaos{number}.rdl" : number < 0 ? $"levels{-number}.rdl" : $"level{number:00}.rdl";
	void RegisterLevels( MountContext context, HogFile hog )
	{
		for ( int i = -3; i <= 27; i++ )
		{
			if ( i == 0 ) continue;
			string name = LevelFile( i );
			if ( hog.Entries.ContainsKey( name ) )
				context.Add( ResourceType.Scene, $"maps/{name}", new RetailSceneLoader( i ) );
		}
		// MISSION.C loads the alternate HOG for the optional Anarchy mission.
		// A missing or damaged add-on must not invalidate the campaign mount.
		try
		{
			var mission = _fileSystem.FindFile( "", "chaos.msn", true ).FirstOrDefault();
			var archive = _fileSystem.FindFile( "", "chaos.hog", true ).FirstOrDefault();
			if ( mission == null || archive == null ) return;
			using var manifest = new StreamReader( _fileSystem.OpenRead( mission ) );
			using var file = _fileSystem.OpenRead( archive );
			var data = HogFile.Read( file );
			if ( !TotalChaosMission.Matches( manifest, data ) ) return;
			for ( int i = 1; i <= TotalChaosMission.Count; i++ )
				context.Add( ResourceType.Scene, $"maps/{LevelFile( i, true )}", new RetailSceneLoader( i, true ) );
		}
		catch ( Exception e ) when ( ArchiveError( e ) )
		{
			Log.Warning( $"Skipping Total Chaos: {e.Message}" );
		}
	}

	internal MineExterior ReadExterior( int number, bool chaos )
	{
		using var file = OpenHog();
		return MineExterior.Read( _hog, file, LevelFile( number, chaos ) );
	}

	internal RetailMine ReadLevel( int number, bool chaos )
	{
		if ( chaos ? number is < 1 or > TotalChaosMission.Count : number is 0 or < -3 or > 27 )
			throw new ArgumentOutOfRangeException( nameof( number ) );
		string name = LevelFile( number, chaos );
		if ( !chaos ) return new RetailMine( ReadHogEntry( name ) ?? throw new InvalidDataException( name ) );
		using var file = _fileSystem.OpenRead( _fileSystem.FindFile( "", "chaos.hog", true ).First() );
		return new RetailMine( HogFile.Read( file ).ReadBytes( file, name ) ?? throw new InvalidDataException( name ) );
	}
}

// The scene loader retains only mission and level. Build runtime objects on the live
// component, never in the mounted template that the engine serializes and clones.
internal sealed class RetailSceneLoader( int number, bool chaos = false ) : SceneLoader<GameMount>
{
	public override string Title => chaos ? $"Descent Total Chaos {number}" :
		number < 0 ? $"Descent secret level {-number}" : $"Descent level {number}";
	protected override void BuildScene()
	{
		Game.ActiveScene.Enabled = false;
		var root = new GameObject( false, Title );
		var level = root.AddComponent<DescentLevel>();
		level.LevelNumber = number;
		level.TotalChaos = chaos;
		level.Standalone = true;
		root.Enabled = true;
	}
}

public sealed partial class DescentLevel : Component
{
	[ConCmd( "descent_level", Help = "Switch to a standalone retail mine (1..27 or -1..-3)." )]
	public static void Load( int number )
	{
		if ( !Networking.IsHost || Game.ActiveScene is null ) return;
		if ( number is < -3 or 0 or > 27 ) { Log.Warning( "Expected level 1..27 or -1..-3." ); return; }
		SwitchMine( number, null );
	}

	[ConCmd( "descent_chaos", Help = "Switch to a Total Chaos arena (1..5)." )]
	public static void LoadChaos( int number )
	{
		if ( !Networking.IsHost || Game.ActiveScene is null ) return;
		if ( number is < 1 or > TotalChaosMission.Count ) { Log.Warning( "Expected arena 1..5." ); return; }
		SwitchMine( number, null, true );
	}

	static bool SwitchMine( int number, MineCarry? pilot, bool chaos = false )
	{
		string destination = $"mount://descent/maps/{GameMount.LevelFile( number, chaos )}.scene";
		if ( SceneFile.Load( destination ) is not { } file || GameMount.Current?.Pig == null )
		{
			Log.Warning( $"Missing {destination}. Refresh the Descent mount to register standalone scenes." );
			return false;
		}
		var current = LaunchArguments.Map;
		var mount = GameMount.Current;
		mount.PendingPilot = pilot;
		LaunchArguments.Map = destination;
		// Send before ChangeScene tears down the old network scene. Roll back
		// the same seats if the engine declines or throws during the switch.
		var outgoing = Networking.IsActive && Connection.All.Count > 1
			? Game.ActiveScene.GetAllComponents<PyroGX>().Where( ship => ship.GetOccupant().IsValid() )
				.Select( ship => ship.Id ).ToArray()
			: Array.Empty<Guid>();
		bool changed = false;
		try
		{
			foreach ( var id in outgoing ) PyroGX.SetSceneEnding( id, true );
			changed = Game.ChangeScene( file );
			return changed;
		}
		finally
		{
			if ( !changed )
			{
				mount.PendingPilot = null;
				LaunchArguments.Map = current;
				foreach ( var id in outgoing ) PyroGX.SetSceneEnding( id, false );
			}
		}
	}
	[Property] public bool Standalone { get; set; }
	[Property] public bool TotalChaos { get; set; }
	[Property] public int LevelNumber { get; set; } = 1;
	[Property] public bool Music { get; set; } = true;
	[Property] public bool SpawnShip { get; set; } = true;
	internal RetailMine Mine { get; private set; }
	internal MineWalls Walls { get; private set; }
	MineMaterials _materials;
	GameObject _root;
	PigFile _pig;
	readonly List<Face> _moving = [];
	readonly List<GameObject> _actors = [];
	PyroGX _startingShip;
	PyroGX _levelShip;
	DescentReactor _core;
	MineClock _clock;
	internal int SimulationTicks { get; private set; }
	internal sealed class Face
	{
		internal RetailMine.Side Side;
		internal ModelRenderer Renderer;
		internal ModelCollider Collider;
		internal Material Last;
		internal int Monitor = -1;
	}

	public Vector3 StartPosition { get; private set; }
	public Rotation StartRotation { get; private set; }
	public bool CanFly( int segment, int side ) => Walls.CanFly( segment, side );
	public int ConnectedSide( int segment, int side ) => Mine.ConnectedSide( segment, side );
	public int Neighbor( int segment, int side ) => Mine.GetSide( segment, side ).Child;
	public int SegmentCount => Mine?.Segments.Length ?? 0;
	public int ObjectCount => Mine?.Objects.Length ?? 0;
	public readonly record struct RobotStart( int ObjectIndex, int Segment, int RobotType, Vector3 Position,
		Rotation Orientation, int Flags, int Behavior, ReadOnlyMemory<byte> AiFlags, int ContainsType,
		int ContainsId, int ContainsCount, int HideSegment );
	public bool TryRobotStart( int index, out RobotStart start )
	{
		start = default;
		if ( (uint)index >= ObjectCount ) return false;
		var obj = Mine.Objects.Span[index];
		if ( obj.Type != 2 ) return false;
		start = new( index, obj.Segment, obj.Id % _pig.Robots.Count, WorldTransform.PointToWorld( obj.Position.Position ),
			WorldRotation * Rotation.LookAt( obj.Forward.Direction, obj.Up.Direction ), obj.Flags, obj.Behavior, obj.AiFlags,
			obj.ContainsType, obj.ContainsId, obj.ContainsCount, obj.HideSegment );
		return true;
	}
	public bool CanRobotOpen( int segment, int side, int robotType, int behavior )
	{
		if ( robotType != 7 && behavior != 0x83 ) return false;
		int index = WallIndex( segment, side );
		if ( index < 0 ) return false;
		var wall = Mine.Walls.Span[index];
		return wall.Type == 2 && wall.Keys == 1 && (Walls.States[index].Flags & 8) == 0;
	}
	public void RobotContact( int segment, int side, int robotType, int behavior )
	{
		if ( Networking.IsHost && CanRobotOpen( segment, side, robotType, behavior ) ) Walls.Toggle( WallIndex( segment, side ) );
	}
	public int WallIndex( int segment, int side ) => Mine.GetSide( segment, side ).Wall;
	internal int Keys( PlayerController player ) => player.IsValid() && player.GetComponent<DescentKeys>() is { } inv && inv.Level == this ? inv.Mask : 0;
	internal void PlayerContact( int index, PlayerController pilot, bool forward = true )
	{
		if ( index >= 0 && Walls != null && pilot.IsValid() )
			HitWall( index, pilot, true, 20, forward );
	}

	internal void HitWall( int index, PlayerController player, bool allowed, int damage, bool feedback )
	{
		int keys = Keys( player );
		if ( Walls.Hit( index, keys, allowed, damage, LevelNumber == 7 && Connection.All.Count > 1 ) ||
			!allowed || !feedback || !player.IsValid() ) return;
		var wall = Mine.Walls.Span[index];
		if ( wall.Type != 2 ) return;
		int message = (keys & wall.Keys) == 0 ? wall.Keys switch { 2 => 1, 4 => 2, 8 => 3, _ => 4 } : 4;
		if ( _levelShip.IsValid() && _levelShip.GetOccupant() == player ) _levelShip.MineMessage( message );
		if ( _guests != null ) foreach ( var ship in _guests )
			if ( ship.IsValid() && ship.GetOccupant() == player ) ship.MineMessage( message );
	}
	public Vector3 Inward( int segment, int side ) => WorldRotation * Mine.GetSide( segment, side ).Planes.First.Direction;
	internal RetailMine.Point LocalPoint( Vector3 position )
	{
		var v = WorldTransform.PointToLocal( position ) * (65536f / PolyModelLoader.UnitScale);
		return RetailMine.Point.FromWorldAxes( v );
	}
	public int FindSegment( Vector3 position, int hint = -1 ) => Mine.FindSegment( LocalPoint( position ), hint );
	public Vector3 SegmentCenter( int segment ) => WorldTransform.PointToWorld( Mine.Center( segment ).Position );
	public Vector3 SideCenter( int segment, int side )
	{
		return WorldTransform.PointToWorld( Mine.Center( segment, side ).Position );
	}

	GameObject Child( string name )
	{
		var obj = new GameObject( true, name ) { NetworkMode = NetworkMode.Never };
		obj.SetParent( _root ?? GameObject, false );
		return obj;
	}

	protected override void OnEnabled()
	{
		if ( Mine == null && GameMount.Current?.Pig != null ) LoadMine();
	}

	void LoadMine()
	{
		var mount = GameMount.Current;
		Mine = mount.ReadLevel( LevelNumber, TotalChaos );
		_pig = mount.Pig;
		_materials = new( mount );
		// Restore clocks before Build resolves the initial animated materials.
		// Claim only this standalone host's pending transition.
		var incoming = Standalone && SpawnShip && Networking.IsHost && Scene == Game.ActiveScene
			? ConsumePilot( ref mount.PendingPilot ) : null;
		_wallFaces = new Face[Mine.Walls.Length];
		_sight = TransparentWall;
		_projectile = TransparentPixel;
		Walls = new( Mine, _pig ) { Occupied = Occupied, Sound = PlaySound, Fireball = WallFireball };
		ResetTriggers();
		_root = Child( Mine.Name );
		try
		{
			Build();
			BuildFans();
			BuildReactor();
			InitGenerators();
			SecondsLeft = 0;
			HostagesTotal = HostagesOnBoard = MapScore = 0;
			PrepareStarts();
			foreach ( var obj in Mine.Objects.Span )
			{
				if ( ReferenceEquals( obj, AssignedStart( 0 ) ) )
				{
					var pose = StartPose( obj );
					StartPosition = pose.Position;
					StartRotation = pose.Rotation;
					if ( Standalone )
					{
						var spawn = Child( "Player start" );
						spawn.WorldTransform = new Transform( StartPosition, StartRotation );
						spawn.AddComponent<SpawnPoint>();
					}
					if ( SpawnShip && Networking.IsHost )
					{
						_levelShip = SpawnPilotShip( new Transform( StartPosition, StartRotation ), Connection.Local );
						if ( incoming is { } pilot ) _levelShip.RestorePilot( pilot );
						if ( Standalone && !Application.IsHeadless ) _startingShip = _levelShip;
					}
				}
				if ( obj.Type is 3 or 7 ) SpawnItem( obj );
			}
			SpawnAuthoredRobots();
			if ( Music ) _root.AddComponent<DescentMusic>().PlayLevel( LevelNumber );
		}
		catch { Unload(); throw; }
	}

	void Build()
	{
		var groups = new Dictionary<(int, int), MineSurface>();
		for ( int s = 0; s < Mine.Segments.Length; s++ )
			for ( int i = 0; i < 6; i++ )
			{
				var side = Mine.GetSide( s, i );
				if ( side.Corners.IsEmpty ) continue;
				bool reactive = _pig.Volatile( side.Texture, side.Overlay ) || _pig.BreakEffect( side.Overlay ) >= 0;
				var wall = side.Wall < 0 ? default : Mine.Walls.Span[side.Wall];
				// WALL.H normal and closed walls cannot animate or open without
				// a wall clip. Their authored side still owns portal/texel tests.
				// Keep all independently mutable or damageable faces separate.
				bool fixedWall = side.Wall >= 0 && wall.Type is 0 or 5 && wall.Clip < 0
					&& !Walls.CanFly( s, i );
				if ( !reactive && (side.Wall < 0 || fixedWall) )
				{
					var key = (side.Texture, side.Overlay);
					if ( !groups.TryGetValue( key, out var group ) ) groups[key] = group = new();
					group.Add( Mine, s, i );
					continue;
				}
				if ( wall.Type == 4 ) continue;
				var surface = new MineSurface();
				var obj = Child( side.Wall < 0 ? $"Surface {s}/{i}" : $"Wall {side.Wall}" );
				obj.WorldPosition = SideCenter( s, i );
				surface.Add( Mine, s, i, obj.LocalPosition );
				var face = CreateFace( obj, side, surface, wall.Type != 3 );
				if ( _pig.BreakEffect( side.Overlay ) >= 0 ) face.Monitor = s * 6 + i;
				if ( side.Wall >= 0 ) _wallFaces[side.Wall] = face;
				_moving.Add( face );
				if ( wall.Type is 1 or 2 || reactive )
				{
					var receiver = obj.AddComponent<DescentWall>();
					receiver.Level = this;
					receiver.Index = side.Wall;
					receiver.Segment = s;
					receiver.Side = i;
					receiver.Surface = face;
				}
			}
		// Static groups have the same transform and lifetime. Preserve each
		// mesh, material and collision shape without a model per texture.
		var shell = Model.Builder;
		bool built = false;
		foreach ( var (key, surface) in groups )
		{
			if ( Application.IsHeadless || !_materials.Animated( key.Item1, key.Item2 ) )
			{
				surface.Append( shell, Application.IsHeadless ? null : _materials.Resolve( key.Item1, key.Item2 ), true );
				built = true;
				continue;
			}
			var side = new RetailMine.Side( -1, -1, key.Item1, key.Item2, default, default );
			_moving.Add( CreateFace( Child( $"Mine {key.Item1}/{key.Item2}" ), side, surface, true ) );
		}
		if ( built ) AttachSurface( Child( "Mine shell" ), shell.Create(), true, !Application.IsHeadless );
	}

	Face CreateFace( GameObject obj, RetailMine.Side side, MineSurface surface, bool solid )
	{
		var material = Application.IsHeadless ? null : Resolve( side );
		if ( !solid && material == null ) return new Face { Side = side };
		var builder = Model.Builder;
		surface.Append( builder, material, solid );
		var parts = AttachSurface( obj, builder.Create(), solid, material != null );
		var face = new Face { Side = side, Last = material, Renderer = parts.Renderer, Collider = parts.Collider };
		UpdateFace( face );
		return face;
	}

	static (ModelRenderer Renderer, ModelCollider Collider) AttachSurface( GameObject obj, Model model, bool solid, bool visible )
	{
		obj.Tags.Add( "descent_surface" );
		ModelRenderer renderer = null;
		ModelCollider collider = null;
		if ( visible )
		{
			renderer = obj.AddComponent<ModelRenderer>();
			renderer.Model = model;
		}
		if ( solid )
		{
			collider = obj.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
		}
		return (renderer, collider);
	}

	internal (int Primary, int Overlay) Textures( RetailMine.Side side )
	{
		int texture = side.Texture, overlay = side.Overlay;
		if ( side.Wall >= 0 && Mine.Walls.Span[side.Wall].Clip is int clip && clip >= 0 )
		{
			int frame = Walls.States[side.Wall].Frame;
			if ( (_pig.WallAnimation( clip ).Flags & 4) != 0 )
			{
				texture = _pig.WallTexture( clip, Math.Max( 0, frame ) );
				overlay = 0;
			}
			else if ( frame >= 0 ) overlay = _pig.WallTexture( clip, frame );
		}
		return (texture, overlay);
	}

	Material Resolve( RetailMine.Side side )
	{
		var (texture, overlay) = Textures( side );
		return _materials.Resolve( texture, overlay );
	}

	void UpdateFace( Face face )
	{
		if ( face.Monitor >= 0 && !Networking.IsHost && _network.IsValid() &&
			_network.Monitors.TryGetValue( face.Monitor, out int overlay ) && face.Side.Overlay != overlay )
			face.Side = face.Side with { Overlay = overlay };
		int i = face.Side.Wall;
		if ( i >= 0 )
		{
			var wall = Mine.Walls.Span[i];
			SyncPortal( i, wall );
			if ( face.Collider.IsValid() ) face.Collider.Enabled = !CanFly( wall.Segment, wall.Side );
			if ( face.Renderer.IsValid() && wall.Type == 3 ) face.Renderer.Enabled = (Walls.States[i].Flags & 32) == 0;
		}
		if ( !face.Renderer.IsValid() ) return;
		var mat = Resolve( face.Side );
		if ( mat != face.Last ) face.Renderer.MaterialOverride = face.Last = mat;
	}

	void PlaySound( int i, int sound )
	{
		var w = Mine.Walls.Span[i];
		DescentEffects.PlayGameSound( sound, SideCenter( w.Segment, w.Side ) );
	}

	bool Occupied( int i )
	{
		var w = Mine.Walls.Span[i];
		var side = Mine.GetSide( w.Segment, w.Side );
		bool Pokes( Vector3 position, float radius )
		{
			var point = LocalPoint( position );
			int size = (int)(radius * 65536 / PolyModelLoader.UnitScale);
			// WALL.C check_poke tests only the two portal cells, from each cell's side.
			if ( Mine.SideMask( point, w.Segment ) == 0 ) return side.Planes.Outside( point, size ) < 0;
			return side.Child >= 0 && Mine.SideMask( point, side.Child ) == 0 &&
				Mine.GetSide( side.Child, ConnectedSide( w.Segment, w.Side ) ).Planes.Outside( point, size ) < 0;
		}
		foreach ( var ship in Scene.GetAllComponents<PyroGX>() )
			if ( ship.Active && Pokes( ship.WorldPosition, ship.MineRadius ) ) return true;
		foreach ( var item in Scene.GetAllComponents<PyroPickup>() )
			if ( item.Level == this && item.Active && !item.Taken && item.CollectionRadius > 0 &&
				Pokes( item.WorldPosition, item.CollectionRadius ) ) return true;
		foreach ( var hostage in Scene.GetAllComponents<DescentHostage>() )
			if ( hostage.Level == this && hostage.Active && !hostage.Rescued && hostage.Radius > 0 &&
				Pokes( hostage.WorldPosition, hostage.Radius ) ) return true;
		foreach ( var shot in Scene.GetAllComponents<DescentShot>() )
			if ( shot.Active && shot.BelongsTo( this ) && shot.CollisionRadius > 0 &&
				Pokes( shot.WorldPosition, shot.CollisionRadius ) ) return true;
		foreach ( var robot in Scene.GetAllComponents<DescentRobot>() )
		{
			if ( !robot.Active || (uint)robot.RobotIndex >= _pig.Robots.Count ) continue;
			float radius = _pig.Models[_pig.Robots[robot.RobotIndex].ModelNumber].Radius * PolyModelLoader.UnitScale;
			if ( Pokes( robot.WorldPosition, radius ) ) return true;
		}
		return false;
	}

	protected override void OnUpdate()
	{
		// A code reload can invalidate the mount before the scene is requested again.
		// Resolve it once at the generation boundary, before releasing the old mine.
		if ( _pig != null && GameMount.Current?.Pig == null && Standalone )
			SceneFile.Load( $"mount://descent/maps/{GameMount.LevelFile( LevelNumber, TotalChaos )}.scene" );
		if ( _pig != GameMount.Current?.Pig ) { Unload(); if ( GameMount.Current?.Pig != null ) LoadMine(); }
		if ( Mine == null ) return;
		// A standalone scene can enable before the host starts networking.
		if ( Networking.IsHost && Networking.IsActive && !_network.IsValid() ) CreateNetwork();
		if ( (_page != null || _ending != null) && Result is { } score ) { UpdateScore( score ); return; }
		UpdateGuests();
		if ( _roundEnding )
		{
			PollRound();
			if ( _changing || Mine == null ) return;
		}
		if ( _triggers == null ) ResetTriggers();
		if ( _startingShip.IsValid() )
		{
			if ( _startingShip.GetOccupant().IsValid() ) _startingShip = null;
			else foreach ( var pilot in Scene.GetAllComponents<PlayerController>() )
			{
				if ( pilot.IsProxy || !pilot.Active || !pilot.UseInputControls ) continue;
				_startingShip.Sit( pilot );
				_startingShip = null;
				break;
			}
		}
		if ( Standalone && Networking.IsHost && Result == null )
		{
			WatchExit( _levelShip );
			if ( _guests != null ) foreach ( var guest in _guests ) WatchExit( guest );
			if ( Mine == null || _page != null || _ending != null ) return;
		}
		int ticks = _clock.Advance( Time.Delta );
		var mine = Mine;
		for ( int left = ticks; left > 0; left-- )
		{
			SimulationTicks++;
			// Do not retain destroyed actors or consumed items for the rest of a mine.
			if ( SimulationTicks % MineClock.Hz == 0 )
			{
				_actors.RemoveAll( static actor => !actor.IsValid() );
				if ( _occupants != null ) foreach ( var list in _occupants ) list?.RemoveAll( static actor => !actor.IsValid() );
			}
			const int frame = MineClock.Frame;
			// GAME.C diminish_palette_towards_normal rolls even at neutral RGB
			// when FrameTime < 1/16. It runs before dead_player_frame.
			if ( Networking.IsHost ) Random15();
			TickDeath( _levelShip );
			if ( _guests != null ) foreach ( var guest in _guests ) TickDeath( guest );
			if ( _roundEnding )
			{
				if ( _levelShip.IsValid() ) _levelShip.StepExit();
				if ( _guests != null ) foreach ( var guest in _guests )
					if ( guest.IsValid() ) guest.StepExit();
			}
			if ( Mine != mine || _page != null || _ending != null || Result is { GameOver: true } ) return;
			// Fuelcen_seconds_left first becomes positive in controlcen_proc.
			if ( _elapsed > 0 && _core.IsValid() && _core.Active && Result == null ) _core.SimulateEffects( frame );
			if ( _escape is { Phase: not EscapePhase.Finished } escape )
			{
				AdvanceEscape( escape );
				if ( escape.Phase == EscapePhase.Finished && Result is { } result ) FinishLevel( result );
				if ( Mine != mine || _page != null || _ending != null ) return;
			}
			TickTriggers( frame );
			TickRobotPickups();
			if ( Networking.IsHost ) Walls.Tick( frame );
			_materials.Tick( frame );
			AdvanceBreaks( frame );
			if ( _levelShip.IsValid() && _levelShip.Active ) _levelShip.StepFlight( left + _clock.Fraction );
			if ( _guests != null ) foreach ( var guest in _guests )
				if ( guest.IsValid() && guest.Active ) guest.StepFlight( left + _clock.Fraction );
			if ( Mine != mine || _page != null ) return;
			if ( Networking.IsHost && _core.IsValid() && !ReactorDestroyed && Result == null )
			{
				bool multi = GeneratorMultiplayer || TotalChaos;
				_core.TrackPilot( _levelShip, multi );
				if ( _guests != null ) foreach ( var guest in _guests ) _core.TrackPilot( guest, multi );
			}
			// GAME.C runs fuelcen_update_all after object movement and trigger crossings.
			if ( Networking.IsHost && _escape == null ) TickGenerators();
			if ( Mine != mine || _page != null || _ending != null ) return;
			ExpireLights();
		}
		SyncMorphLights();
		if ( Networking.IsHost && _network.IsValid() )
		{
			if ( _network.Score != MapScore ) _network.Score = MapScore;
			if ( _network.Rescued != HostagesOnBoard ) _network.Rescued = HostagesOnBoard;
		}
		if ( ticks > 0 )
		{
			if ( Networking.IsHost && _network.IsValid() && ReactorDestroyed )
			{
				_network.Duration = _duration;
				_network.Elapsed = _elapsed;
			}
			foreach ( var face in _moving ) UpdateFace( face );
		}
		UpdateFans();
	}

	protected override void OnDisabled() => Unload();
	void Unload()
	{
		_clock = default;
		SimulationTicks = 0;
		Exterior = null;
		ClearEscape();
		ClearScore();
		_escape = null;
		ExitTunnel = null;
		Result = null;
		_levelShip = null;
		_core = null;
		_network = null;
		_elapsed = _duration = _flashAngle = 0;
		StopFans();
		_stereo = null;
		_fans = null;
		_renderPast = null;
		_listener = -1;
		_startingShip = null;
		_triggers = null;
		foreach ( var actor in _actors ) if ( actor.IsValid() ) actor.Destroy();
		foreach ( var keys in Scene.GetAllComponents<DescentKeys>() ) if ( keys.Level == this ) keys.Destroy();
		_actors.Clear();
		foreach ( var drop in _robotPickups ) if ( drop.Actor.IsValid() ) drop.Actor.Destroy();
		_robotPickups.Clear();
		_extraRobots = 0;
		_makers = null;
		_occupants = null;
		_generatorPilot = null;
		_enabledMakers = 0;
		_lightEnd = null;
		_morphEnd = null;
		_lightMask = 0;
		_lightView?.Dispose();
		_lightView = null;
		_random.State = 1;
		_starts = null;
		_arenaOrder = null;
		_guests = null;
		_viewFrame = 0;
		_moving.Clear();
		_breaks.Clear();
		if ( _root.IsValid() ) _root.Destroy();
		_root = null;
		_materials = null;
		_wallFaces = null;
		_sight = _projectile = null;
		_pig = null;
		Mine = null;
		Walls = null;
	}
}

public sealed class DescentWall : Component, Component.IDamageable
{
	internal DescentLevel Level;
	public int Index { get; internal set; }
	public int Segment { get; internal set; }
	public int Side { get; internal set; }
	internal DescentLevel.Face Surface;
	public int Overlay => Surface.Side.Overlay;
	public bool IsVolatile => Level.IsVolatile( Surface.Side );
	internal void Bump( PlayerController pilot )
	{
		if ( Level.IsValid() ) Level.PlayerContact( Index, pilot );
	}
	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !Level.IsValid() || Level.Walls == null || !hit.Attacker.IsValid() ) return;
		var attacker = hit.Attacker;
		var shot = hit.Weapon.IsValid() ? hit.Weapon.GetComponent<DescentShot>() : null;
		if ( shot.IsValid() ) return; // DescentShot delivers its direct contact before splash damage.
		Strike( attacker, hit.Position, hit.Damage, 0 );
	}
	internal void Strike( GameObject attacker, Vector3 position, float damage, float impactSize )
	{
		Level.Impact( this, position, impactSize );
		if ( Index < 0 ) return;
		var player = attacker.GetComponentInParent<PlayerController>();
		var ship = attacker.GetComponentInParent<PyroGX>();
		if ( !player.IsValid() && ship.IsValid() ) player = ship.GetOccupant();
		Level.HitWall( Index, player, player.IsValid() || ship.IsValid(), (int)(damage * 65536), true );
	}
}

public sealed class DescentKeys : Component
{
	internal DescentLevel Level;
	internal int Mask;
	internal bool Collect( DescentLevel level, int id )
	{
		if ( Level != level ) { Mask = 0; Level = level; }
		int bit = 2 << (id - 4);
		if ( (Mask & bit) != 0 ) return false;
		Mask |= bit;
		return true;
	}
	protected override void OnUpdate() { if ( !Level.IsValid() || Level.Mine == null ) Destroy(); }
}

public sealed partial class PyroGX
{
	internal float MineRadius => Radius;
}
