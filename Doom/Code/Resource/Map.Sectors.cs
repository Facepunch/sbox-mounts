using System;
using Doom.Wad;

namespace Doom;

/// <summary>
/// Works out, before any geometry is built, which sectors can move and how far. A sector is
/// movable when a line special targets it (by tag, or by being behind a door line), it's part of a
/// staircase or donut one of those starts, or its sector special is a timed door. How far its planes
/// travel comes from the same destination rules the runtime movers use.
/// </summary>
partial class MapLoader
{
	private int[][] _neighbours;
	private List<int>[] _sectorLines;
	private LineSpecial[] _lineSpecials;
	private List<(SectorAction Action, int Amount)>[] _actions;
	private bool[] _dynamic;
	private (float Min, float Max)[] _floorRange;
	private (float Min, float Max)[] _ceilingRange;
	private int[] _stairNext;
	private readonly Dictionary<int, List<int[]>> stairChains = [];
	private (int Ring, int Outer)[] _donuts;
	private float[] _shortestLower, _shortestUpper;
	private readonly List<(int Sector, int Model, bool MoveCeiling)> _linkedFloorTargets = [];

	/// <summary>
	/// Which sectors become movable objects. By default, those a supported special can move.
	/// Everything else is baked into the static model.
	/// </summary>
	protected virtual bool IsDynamic( int sector ) => _actions[sector] is not null;

	public bool IsSectorDynamic( int sector ) => _dynamic[sector];

	private BossFloor.Rule[] bossRules;

	private BossFloor.Rule[] BossRules()
	{
		if ( Wads.Info( Map.Name )?.BossActions is not { } actions )
			return Map.Name switch
			{
				"E1M8" => [new( 3003, 666, SectorAction.FloorLowerToLowest )],
				"E2M8" => [new( 16, 0, SectorAction.Exit )],
				"E3M8" => [new( 7, 0, SectorAction.Exit )],
				"E4M6" => [new( 16, 666, SectorAction.DoorBlazeOpen )],
				"E4M8" => [new( 7, 666, SectorAction.FloorLowerToLowest )],
				"MAP07" => [new( 67, 666, SectorAction.FloorLowerToLowest ), new( 68, 667, SectorAction.FloorRaiseToTexture )],
				_ => []
			};

		var rules = new List<BossFloor.Rule>();
		foreach ( var (actor, special, tag) in actions )
		{
			int id = Wads.BossActorId( actor );
			if ( id == 0 || LineSpecials.Find( special ) is not { } line ) continue;
			rules.Add( new( id, tag, line.Action, line.Amount ) );
			if ( line.Secondary != SectorAction.None ) rules.Add( new( id, tag, line.Secondary, line.Amount ) );
		}
		return rules.ToArray();
	}

	private void AnalyseSectors()
	{
		int count = _sectors.Count;

		_actions = new List<(SectorAction, int)>[count];
		_stairNext = new int[count];
		_donuts = new (int, int)[count];
		_lineSpecials = new LineSpecial[_lines.Count];
		Array.Fill( _stairNext, -1 );
		Array.Fill( _donuts, (-1, -1) );
		_stairReach = [];
		stairChains.Clear();

		ReadSectorBoundaries();
		FindLineTargets();
		bossRules = BossRules();
		bool hasKeen = Map.Things.Any( thing => thing.Type == 72 );

		for ( int i = 0; i < count; i++ )
		{
			foreach ( var rule in bossRules )
				if ( rule.Tag != 0 && rule.Tag == _sectors[i].Tag ) AddAction( i, rule.Action, rule.Amount );
			if ( hasKeen && _sectors[i].Tag == CommanderKeen.DoorTag ) AddAction( i, SectorAction.DoorOpen, 0 );
			switch ( SectorSpecials.Type( _sectors[i].Special ) )
			{
				case SectorSpecial.DoorCloseIn30 or SectorSpecial.DoorRaiseIn5Minutes:
					AddAction( i, SectorAction.DoorRaise, 0 );
					break;
			}
		}

		_dynamic = new bool[count];
		for ( int i = 0; i < count; i++ )
			_dynamic[i] = IsDynamic( i );

		ComputeRanges();
		ComputeLights();
	}

	private SectorHeights Rest( int sector ) => new( _sectors[sector].FloorHeight, _sectors[sector].CeilingHeight );

	private IEnumerable<SectorHeights> RestNeighbours( int sector ) => _neighbours[sector].Select( Rest );

	private void AddAction( int sector, SectorAction action, int amount )
		=> (_actions[sector] ??= []).Add( (action, amount) );

	// Both sides contribute texture heights, even on self-referencing lines.
	private void ReadSectorBoundaries()
	{
		_sectorLines = new List<int>[_sectors.Count];
		var neighbours = new List<int>[_sectors.Count];
		_shortestLower = new float[_sectors.Count];
		_shortestUpper = new float[_sectors.Count];
		for ( int i = 0; i < _lines.Count; i++ )
		{
			var line = _lines[i];
			int front = SectorOf( i, true ), back = SectorOf( i, false );
			if ( front >= 0 ) (_sectorLines[front] ??= []).Add( i );
			if ( back >= 0 && back != front ) (_sectorLines[back] ??= []).Add( i );
			if ( front < 0 || back < 0 || !line.Has( LinedefFlags.TwoSided ) ) continue;
			if ( front != back )
			{
				(neighbours[front] ??= []).Add( back );
				(neighbours[back] ??= []).Add( front );
			}
			ReadSide( _sides[line.RightSidedef], front, back );
			ReadSide( _sides[line.LeftSidedef], front, back );
		}
		_neighbours = neighbours.Select( n => n?.Distinct().ToArray() ?? [] ).ToArray();

		void ReadSide( Sidedef side, int a, int b )
		{
			Include( side.Lower, _shortestLower, a, b );
			Include( side.Upper, _shortestUpper, a, b );
		}

		void Include( string texture, float[] heights, int a, int b )
		{
			if ( !Sidedef.IsSet( texture ) ) return;
			float height = TextureSize( texture ).Height;
			if ( heights[a] == 0 || height < heights[a] ) heights[a] = height;
			if ( heights[b] == 0 || height < heights[b] ) heights[b] = height;
		}
	}

	private void FindLineTargets()
	{
		var unknown = new HashSet<int>();
		ILookup<int, int> linesById = null;
		ILookup<ushort, int> sectorsByTag = null;
		_wallScroll.Clear();
		_planeLightSources.Clear();
		_planeScroll.Clear();
		_planeOffsets.Clear();
		_carryVelocity.Clear();
		_carryControls.Clear();
		_floorFriction.Clear();
		_linkedFloorTargets.Clear();

		for ( int i = 0; i < _lines.Count; i++ )
		{
			var line = _lines[i];
			if ( line.Special == 0 ) continue;
			if ( line.Special == 223 )
			{
				if ( LineVector( line ) is not { } delta ) continue;
				float x = MathF.Abs( delta.x ), y = MathF.Abs( delta.y );
				int length = (int)(MathF.Max( x, y ) + MathF.Min( x, y ) / 2);
				int retained = (int)Math.Min( 65536, 0xd000 + 0x1eb8L * length / 128 );
				// Scale the native floor grip by the loss of momentum relative to an ordinary floor.
				_floorFriction[line.Tag] = (Surface.FindByName( "default" )?.Friction ?? 1f) * (65536 - retained) / (65536 - 0xe800);
				continue;
			}
			if ( line.Special is >= 2048 and <= 2050 )
			{
				if ( LineVector( line ) is not { } delta ) continue;
				var offset = new Vector2( -delta.x, delta.y ) / FlatSize;
				if ( line.Special != 2049 ) _planeOffsets[(line.Tag, false)] = _planeOffsets.GetValueOrDefault( (line.Tag, false) ) + offset;
				if ( line.Special != 2048 ) _planeOffsets[(line.Tag, true)] = _planeOffsets.GetValueOrDefault( (line.Tag, true) ) + offset;
				continue;
			}
			if ( line.Special is 271 or 272 )
			{
				skyTransfers[line.Tag] = i;
				continue;
			}
			if ( line.Special is 254 or 1024 or 2084 )
			{
				linesById ??= Enumerable.Range( 0, _lines.Count ).ToLookup( index => _lines[index].Id );
				AddTaggedWallScroll( i, linesById[line.Tag] );
				continue;
			}
			if ( line.Special is 216 or >= 246 and <= 248 or >= 250 and <= 253 )
			{
				if ( LineVector( line ) is not { } delta ) continue;
				var step = delta / 32f;
				if ( line.Special is 216 or >= 246 and <= 248 )
				{
					int source = SectorOf( i, true );
					if ( source < 0 ) continue;
					if ( !_carryControls.TryGetValue( line.Tag, out var controls ) ) _carryControls[line.Tag] = controls = [];
					var mode = line.Special switch
					{
						216 => Conveyor.Effect.AccelerateCarry,
						246 => Conveyor.Effect.Scroll,
						247 => Conveyor.Effect.Carry,
						_ => Conveyor.Effect.ScrollAndCarry
					};
					controls.Add( (source, step, mode) );
					continue;
				}
				if ( line.Special != 252 )
				{
					var key = (line.Tag, line.Special == 250);
					_planeScroll[key] = _planeScroll.GetValueOrDefault( key ) + new Vector2( -step.x, step.y ) / FlatSize;
				}
				if ( line.Special is 252 or 253 )
					_carryVelocity[line.Tag] = _carryVelocity.GetValueOrDefault( line.Tag ) + new Vector3( step.x, step.y, 0 ) * (_scale * MovableSector.TicRate);
				continue;
			}
			if ( line.Special == 260 )
			{
				if ( line.Tag != 0 ) _translucentTags.Add( line.Tag );
				continue;
			}

			// A light transfer takes its level and animation from the sector on the line’s front side.
			if ( line.Special is 213 or 261 )
			{
				int source = SectorOf( i, true );
				if ( source >= 0 ) _planeLightSources[(line.Tag, line.Special == 261)] = source;
				continue;
			}

			if ( LineSpecials.Find( line.Special ) is not { } special )
			{
				if ( unknown.Add( line.Special ) )
					Log.Trace( $"Doom: {Map.Name} uses line special {line.Special}, which isn't supported" );
				continue;
			}

			if ( special.Action == SectorAction.ElevatorToFloor )
			{
				int front = SectorOf( i, true );
				if ( front < 0 ) continue;
				special = special with { Amount = _sectors[front].FloorHeight };
			}
			_lineSpecials[i] = special;

			if ( special.Trigger == LineTrigger.Push )
			{
				int back = SectorOf( i, false );
				if ( back >= 0 )
				{
					if ( special.Action == SectorAction.GeneralizedStairs ) AddGeneralizedStairs( i, back );
					else AddAction( back, special.Action, special.Amount );
				}
				continue;
			}

			// Vanilla would act on every untagged sector here, which is never what the map meant.
			if ( !special.UsesTag || line.Tag == 0 ) continue;

			sectorsByTag ??= Enumerable.Range( 0, _sectors.Count ).ToLookup( s => _sectors[s].Tag );
			foreach ( int s in sectorsByTag[line.Tag] )
			{
				if ( special.Action == SectorAction.ElevatorToFloor ) _linkedFloorTargets.Add( (s, SectorOf( i, true ), true) );

				foreach ( var action in (SectorAction[])[special.Action, special.Secondary] )
				{
					switch ( action )
					{
						case SectorAction.None or SectorAction.Teleport or SectorAction.SilentTeleport or SectorAction.LineTeleport or SectorAction.Exit or SectorAction.SecretExit
							or SectorAction.LightTurnOn or SectorAction.LightTurnOff or SectorAction.LightStartStrobing
							or SectorAction.CeilingCrushStop or SectorAction.PlatStop or SectorAction.ScrollWall:
							break;

						case SectorAction.GeneralizedStairs:
							AddGeneralizedStairs( i, s );
							break;

						case SectorAction.Stairs8 or SectorAction.Stairs16Turbo:
							AddStairs( s, action == SectorAction.Stairs8 ? 8 : 16 );
							break;

						case SectorAction.Donut:
							AddDonut( s );
							break;

						default:
							AddAction( s, action, special.Amount );
							break;
					}
				}
			}
		}
	}

	private void AddTaggedWallScroll( int control, IEnumerable<int> targets )
	{
		var line = _lines[control];
		var step = LineVector( line ).GetValueOrDefault() / 32f;
		if ( line.Special != 254 )
		{
			if ( line.Tag == 0 || !TryGetSide( control, true, out var side, out _, out _ ) ) return;
			step = new Vector2( -side.OffsetX, side.OffsetY ) / 8f;
		}

		foreach ( int index in targets )
		{
			if ( index == control ) continue;
			var target = _lines[index];
			var scroll = step;
			if ( line.Special == 254 )
			{
				var axis = LineVector( target ).GetValueOrDefault().Normal;
				scroll = new Vector2( -Vector2.Dot( step, axis ), step.y * axis.x - step.x * axis.y );
			}
			Add( target.RightSidedef, scroll );
			if ( line.Special == 2084 ) Add( target.LeftSidedef, new Vector2( -scroll.x, scroll.y ) );
		}

		void Add( ushort side, Vector2 scroll )
		{
			if ( side != Linedef.NoSidedef && side < _sides.Count )
				_wallScroll[side] = _wallScroll.GetValueOrDefault( side ) + scroll;
		}
	}

	private Vector2? LineVector( Linedef edge )
	{
		if ( edge.StartVertex >= _vertexes.Count || edge.EndVertex >= _vertexes.Count ) return null;
		var a = _vertexes[edge.StartVertex];
		var b = _vertexes[edge.EndVertex];
		return new Vector2( b.X - a.X, b.Y - a.Y );
	}

	private void AddGeneralizedStairs( int line, int start )
	{
		var stairs = new SectorMoves.Stairs( _lines[line].Special );
		if ( !stairChains.TryGetValue( line, out var chains ) ) stairChains[line] = chains = [];
		var chain = new List<int>();
		AddStairs( start, stairs.Step, chain, stairs.IgnoreTexture );
		chains.Add( chain.ToArray() );
		if ( _lineSpecials[line].Repeat )
			for ( int i = 0; i < chain.Count; i++ )
				_stairReach.Add( (chain[i], _sectors[start].FloorHeight - i * stairs.Step) );
	}

	private void AddStairs( int start, float stepSize, List<int> chain = null, bool ignoreTexture = false )
	{
		var flat = _sectors[start].FloorFlat;
		var visited = new HashSet<int>();
		float height = _sectors[start].FloorHeight;
		int sector = start;
		while ( sector >= 0 )
		{
			visited.Add( sector );
			chain?.Add( sector );
			AddAction( sector, SectorAction.Stairs8, 0 );
			height += stepSize;
			_stairReach.Add( (sector, height) );

			int next = -1;
			foreach ( int line in _sectorLines[sector] ?? [] )
			{
				if ( !_lines[line].Has( LinedefFlags.TwoSided ) || SectorOf( line, true ) != sector ) continue;
				int back = SectorOf( line, false );
				if ( back < 0 || visited.Contains( back ) || (!ignoreTexture && _sectors[back].FloorFlat != flat) ) continue;
				next = back;
				break;
			}
			if ( chain is null && next >= 0 ) _stairNext[sector] = next;
			sector = next;
		}
	}

	/// <summary>Floor heights stairs and donuts send sectors to, worked out when their chains are traced.</summary>
	private List<(int Sector, float Height)> _stairReach;

	/// <summary>
	/// the ring is the sector across the pillar's first line; the target height is the
	/// floor behind the first of the ring's lines whose back isn't the pillar.
	/// </summary>
	private void AddDonut( int pillar )
	{
		int firstLine = _sectorLines[pillar]?[0] ?? -1;
		if ( firstLine < 0 || !_lines[firstLine].Has( LinedefFlags.TwoSided ) ) return;

		int ring = SectorOf( firstLine, true ) == pillar ? SectorOf( firstLine, false ) : SectorOf( firstLine, true );
		if ( ring < 0 ) return;

		foreach ( int i in _sectorLines[ring] )
		{
			int back = SectorOf( i, false );
			if ( back == pillar || back < 0 ) continue;

			_donuts[pillar] = (ring, back);
			AddAction( pillar, SectorAction.Donut, 0 );
			AddAction( ring, SectorAction.Donut, 0 );
			_linkedFloorTargets.Add( (pillar, back, false) );
			_linkedFloorTargets.Add( (ring, back, false) );
			return;
		}
	}

	/// <summary>
	/// How far each movable plane can travel, in map units. Walls between a moving plane and its
	/// neighbour are built tall enough to cover the whole range.
	/// </summary>
	private void ComputeRanges()
	{
		int count = _sectors.Count;
		_floorRange = new (float, float)[count];
		_ceilingRange = new (float, float)[count];

		for ( int i = 0; i < count; i++ )
		{
			var rest = Rest( i );
			_floorRange[i] = (rest.Floor, rest.Floor);
			_ceilingRange[i] = (rest.Ceiling, rest.Ceiling);

			if ( !_dynamic[i] || _actions[i] is null ) continue;

			var neighbours = RestNeighbours( i ).ToArray();
			foreach ( var (action, amount) in _actions[i] )
			{
				foreach ( var (ceiling, height) in SectorMoves.Reach( action, amount, rest, neighbours, _shortestLower[i], _shortestUpper[i] ) )
					Extend( i, ceiling, height );
			}
		}

		foreach ( var (sector, height) in _stairReach )
			Extend( sector, false, height );

		// A switch can itself ride an elevator. Follow linked floor ranges until they stop growing.
		bool changed;
		do
		{
			changed = false;
			foreach ( var (sector, model, moveCeiling) in _linkedFloorTargets )
			{
				var before = _floorRange[sector];
				var (low, high) = _floorRange[model];
				Extend( sector, false, low );
				Extend( sector, false, high );
				if ( moveCeiling )
				{
					var gap = _sectors[sector].CeilingHeight - _sectors[sector].FloorHeight;
					Extend( sector, true, low + gap );
					Extend( sector, true, high + gap );
				}
				changed |= before != _floorRange[sector];
			}
		} while ( changed );
	}

	private void Extend( int sector, bool ceiling, float height )
	{
		ref var range = ref (ceiling ? ref _ceilingRange[sector] : ref _floorRange[sector]);
		range = (MathF.Min( range.Min, height ), MathF.Max( range.Max, height ));
	}
}
