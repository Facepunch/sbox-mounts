using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

public sealed partial class DescentLevel
{
	const int MorphClip = 10;
	static bool GeneratorMultiplayer => Networking.IsActive && Connection.All.Count > 1;
	MineGeneratorClock[] _makers;
	List<GameObject>[] _occupants;
	int _enabledMakers;
	int _reactorSlot;
	PyroGX _generatorPilot;
	Point _pilotPosition;
	readonly MineRandom _random = new();
	public int Random15() => _random.Next();

	void InitGenerators()
	{
		if ( !Networking.IsHost || Mine.Generators.IsEmpty ) return;
		_makers = new MineGeneratorClock[Mine.Generators.Length];
		_occupants = new List<GameObject>[_makers.Length];
		for ( int i = 0; i < _makers.Length; i++ ) _makers[i].Lives = 3;
		_reactorSlot = 0;
		foreach ( var cell in Mine.Segments.Span )
		{
			if ( cell.Special == 3 ) break;
			if ( cell.Special == 4 ) _reactorSlot++;
		}
	}

	// OBJECT.C obj_link prepends on entering a cell. Only maker cells
	// need a local ordering, and only robots and players can block them.
	public void RobotRelink( DescentRobot robot, int previous, int segment )
	{
		if ( robot.IsValid() ) RelinkGenerator( robot.GameObject, previous, segment );
	}

	internal void RelinkGenerator( GameObject actor, int previous, int segment )
	{
		if ( _occupants == null || previous == segment ) return;
		int Index( int s ) => (uint)s < SegmentCount && Mine.Segments.Span[s].Special == 4 ? Mine.Segments.Span[s].Generator : -1;
		int from = Index( previous ), to = Index( segment );
		if ( from >= 0 ) _occupants[from]?.Remove( actor );
		if ( to < 0 ) return;
		var list = _occupants[to] ??= new();
		if ( !list.Contains( actor ) ) list.Add( actor );
	}

	void TriggerGenerator( int segment, PyroGX ship )
	{
		if ( _makers == null ) return;
		var cell = Mine.Segments.Span[segment];
		if ( cell.Special != 4 || !_makers[cell.Generator].Trigger( Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 ) ) ) return;
		_enabledMakers++;
		ref var clock = ref _makers[cell.Generator];
		int slot = cell.Generator * 3 + clock.Lives;
		_lightEnd ??= new int[_makers.Length * 3];
		_lightEnd[slot] = SimulationTicks + clock.Life / MineClock.Frame + 1;
		SetLights( _lightMask | (1UL << slot) );
		_generatorPilot = ship;
		_pilotPosition = LocalPoint( ship.WorldPosition );
		GeneratorTriggered?.Invoke( segment );
	}

	void TickGenerators()
	{
		if ( Result != null ) return;
		if ( _enabledMakers == 0 )
		{
			Countdown( MineClock.Frame, MineClock.Frame );
			return;
		}
		var pilot = _levelShip.IsValid() ? _levelShip : _generatorPilot;
		if ( pilot.IsValid() ) _pilotPosition = LocalPoint( pilot.WorldPosition );
		int difficulty = Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 );
		bool multi = GeneratorMultiplayer;
		// fuelcen_update_all interleaves controlcen_proc with the makers.
		var mine = Mine;
		for ( int i = 0; i <= _makers.Length; i++ )
		{
			if ( i == _reactorSlot )
			{
				Countdown( MineClock.Frame, MineClock.Frame );
				if ( Mine != mine || Result != null ) return;
			}
			if ( i == _makers.Length ) break;
			ref var clock = ref _makers[i];
			if ( !clock.Enabled ) continue;
			var maker = Mine.Generators.Span[i];
			bool advance = clock.Advance( maker.Robots, _extraRobots );
			if ( !clock.Enabled ) _enabledMakers--;
			if ( !advance ) continue;
			int segment = maker.Segment;
			var center = Mine.Center( segment );
			if ( clock.Morphing )
			{
				int type = clock.Finish( (int)(_pig.ClipFrame( MorphClip, 0 ).Duration * 65536), maker.Robots, _random.Roll );
				if ( type >= 0 ) GenerateRobot( maker, type, center );
				continue;
			}

			int delay = MineGeneratorClock.Delay( multi, (_pilotPosition - center).QuickLength(), _random.Roll );
			if ( clock.Timer <= delay ) continue;
			int live = 0;
			foreach ( var actor in _actors )
				if ( actor.IsValid() && actor.GetComponent<MineGeneratedRobot>() is { } generated &&
					generated.Station == maker.Station ) live++;
			if ( !clock.CanStart( difficulty, live ) ) continue;
			if ( GeneratorBlocked( segment, pilot ) )
			{
				clock.Timer = delay / 2;
				continue;
			}
			var point = WorldTransform.PointToWorld( center.Position );
			DescentEffects.PlayClip( MorphClip, point, 10 * PolyModelLoader.UnitScale );
			int sound = _pig.ClipSound( MorphClip );
			if ( sound >= 0 ) DescentEffects.PlayGameSound( sound, point );
			clock.Flash();
			BeginMorphLight( i );
		}
		if ( _enabledMakers == 0 ) _generatorPilot = null;
	}

	void GenerateRobot( RetailMine.Generator maker, int type, Point center )
	{
		// create_morph_robot starts with vmd_identity_matrix. robotmaker_proc
		// then faces the player using the identity up vector, not the room up.
		var forward = _pilotPosition - center;
		var basis = RetailMine.Attitude.Look( forward, new Point( 0, 65536, 0 ) );
		var rotation = forward == default ? Rotation.Identity : Rotation.LookAt( basis.Forward.Direction,
			basis.Up == default ? Vector3.Backward * Math.Sign( forward.Y ) : basis.Up.Direction );
		var actor = CreateMineRobot( type, new Transform( WorldTransform.PointToWorld( center.Position ), WorldRotation * rotation ) );
		var generated = actor.AddComponent<MineGeneratedRobot>();
		generated.Level = this;
		generated.Segment = maker.Segment;
		generated.Station = maker.Station;
		_extraRobots++;
		RelinkGenerator( actor, -1, maker.Segment );
		// FUELCEN.C creates the path before the next station consumes rand().
		actor.GetComponent<DescentRobot>( true ).PrepareGeneratorRoute( generated );
		ActivateMineRobot( actor );
	}

	bool GeneratorBlocked( int segment, PyroGX pilot )
	{
		// COLLIDE.C acts on the first robot or player in the segment, not
		// just objects touching the center point. No test during the flash.
		var list = _occupants[Mine.Segments.Span[segment].Generator];
		if ( list != null )
		{
			for ( int i = list.Count - 1; i >= 0; i-- )
			{
				var actor = list[i];
				if ( !actor.IsValid() || Mine.SideMask( LocalPoint( actor.WorldPosition ), segment ) != 0 )
				{
					list.RemoveAt( i );
					continue;
				}
				if ( actor.GetComponent<PyroGX>() is { } ship )
				{
					if ( ship.PilotExploded ) continue;
					PlayerInGenerator( ship, segment );
					return true;
				}
				if ( actor.GetComponent<DescentRobot>() is { } robot ) { RobotInGenerator( robot, segment ); return true; }
			}
		}
		// A Sandbox teleport can precede the next navigation or flight update.
		if ( pilot.IsValid() && pilot.Active && !pilot.PilotExploded && Mine.SideMask( LocalPoint( pilot.WorldPosition ), segment ) == 0 )
		{
			PlayerInGenerator( pilot, segment );
			return true;
		}
		for ( int i = _actors.Count - 1; i >= 0; i-- )
		{
			var actor = _actors[i];
			if ( !actor.IsValid() ) continue;
			if ( actor.GetComponent<DescentRobot>() is not { } robot ) continue;
			var point = LocalPoint( robot.WorldPosition );
			if ( Mine.SideMask( point, segment ) != 0 ) continue;
			RobotInGenerator( robot, segment );
			return true;
		}
		return false;
	}

	void RobotInGenerator( DescentRobot robot, int segment )
	{
		var info = _pig.Robots[robot.RobotIndex];
		DescentEffects.PlayGameSound( 20, robot.WorldPosition );
		if ( info.Explosion1VClip >= 0 )
		{
			float radius = _pig.Models[info.ModelNumber].Radius * PolyModelLoader.UnitScale;
			DescentEffects.PlayClip( info.Explosion1VClip, robot.WorldPosition, radius * 3 / 8 );
		}
		var direction = ExitDirection( segment, LocalPoint( robot.WorldPosition ), false );
		robot.GeneratorContact( WorldRotation * direction.Scale( 8 * 65536 ).Position );
	}

	void PlayerInGenerator( PyroGX ship, int segment )
	{
		DescentEffects.PlayGameSound( 71, ship.WorldPosition );
		DescentEffects.PlayClip( 1, ship.WorldPosition, 5 * PolyModelLoader.UnitScale );
		ship.GeneratorContact( this, ExitDirection( segment, LocalPoint( ship.WorldPosition ), true ) );
	}

	Point ExitDirection( int segment, Point point, bool player )
	{
		Point direction = default;
		// Both original loops overwrite the direction for every flyable side.
		for ( int side = 0; side < 6; side++ )
		{
			if ( !CanFly( segment, side ) ) continue;
			direction = (Mine.Center( segment, side ) - point).QuickUnit();
			if ( !player ) continue;
			var noise = new Point( (Random15() - 16384) | 1, Random15() - 16384, Random15() - 16384 ).QuickUnit();
			direction = (direction + noise.Ratio( 1, 4 )).QuickUnit();
		}
		return direction;
	}
}

public sealed partial class PyroGX
{
	internal void GeneratorContact( DescentLevel level, Point direction )
	{
		_velocity += level.WorldRotation * direction.Scale( 64 * One ).Scale( Div( One, Fixed( Data.Ship.Mass ) ) ).Position;
		DamageShip( 4 );
	}
}
