using System;

namespace Doom;

/// <summary>
/// The parts of a level that do something: movable sectors, special lines and damaging floors.
/// </summary>
partial class MapLoader
{
	private MovableSector[] _sectorComponents;

	/// <summary>Half the thickness of a walk-over line's trigger, in map units. A crossing is seen while a player is inside it.</summary>
	private const float WalkTriggerDepth = 16f;

	/// <summary>How far in front of a switch its use volume reaches, in map units.</summary>
	private const float UseTriggerDepth = 2f;

	private void BuildSpecials()
	{
		BuildSectors();
		BuildLines();
		BuildPainFloors();
	}

	/// <summary>The sound event for a DS* lump, from whichever WAD in the stack provides it.</summary>
	protected SoundEvent LoadSound( string lump )
	{
		if ( Wads.FindSound( lump, out var owner ) is null ) return null;
		return GameResource.Load<SoundEvent>( Host.Url( GameMount.SoundEventPath( owner.Name, lump ) ) );
	}

	private string PlaneMaterialPath( int sector, bool ceiling )
	{
		var s = _sectors[sector];
		var flat = ceiling ? s.CeilingFlat : s.FloorFlat;
		return (IsSkyFlat( flat ) ? SkyMaterial( sector ) : FlatMaterial( flat )).ResourcePath;
	}

	private void BuildSectors()
	{
		_sectorComponents = new MovableSector[_sectors.Count];

		for ( int i = 0; i < _sectors.Count; i++ )
		{
			if ( !_dynamic[i] ) continue;

			var s = _sectors[i];
			var sector = _sectorComponents[i] = _sectorGeometry[i].Object.AddComponent<MovableSector>();
			sector.Scale = _scale;
			sector.Index = i;
			if ( s.Tag != 0 ) _sectorGeometry[i].Object.Tags.Add( MovableSector.TagFor( s.Tag ) );
			sector.Tag = s.Tag;
			sector.Special = s.Special;
			sector.Floor = _sectorGeometry[i].Floor.Object;
			sector.Ceiling = _sectorGeometry[i].Ceiling.Object;
			sector.FloorOrigin = _sectorGeometry[i].Floor.Origin;
			sector.CeilingOrigin = _sectorGeometry[i].Ceiling.Origin;
			sector.RestFloor = s.FloorHeight;
			sector.RestCeiling = s.CeilingHeight;
			sector.ShortestLowerTexture = _shortestLower[i];
			sector.ShortestUpperTexture = _shortestUpper[i];
			sector.DoorOpenSound = LoadSound( "DSDOROPN" );
			sector.DoorCloseSound = LoadSound( "DSDORCLS" );
			sector.BlazeOpenSound = LoadSound( "DSBDOPN" );
			sector.BlazeCloseSound = LoadSound( "DSBDCLS" );
			sector.PlatStartSound = LoadSound( "DSPSTART" );
			sector.PlatStopSound = LoadSound( "DSPSTOP" );
			sector.StoneMoveSound = LoadSound( "DSSTNMOV" );
		}

		for ( int i = 0; i < _sectors.Count; i++ )
		{
			var sector = _sectorComponents[i];
			if ( sector is null ) continue;

			foreach ( var (action, amount) in _actions[i] ?? [] )
			{
				if ( !LineSpecials.ChangesFlat( action, amount ) ) continue;
				bool ceiling = action == SectorAction.GeneralizedPlane && new SectorMoves.Plane( amount ).Ceiling;
				var surface = (ceiling ? sector.Ceiling : sector.Floor).GetOrAddComponent<PlaneMaterial>();
				surface.OriginalPath ??= PlaneMaterialPath( i, ceiling );
				if ( surface.Neighbours is not null || (action != SectorAction.FloorLowerAndChange && (action != SectorAction.GeneralizedPlane || (amount & 32) == 0)) ) continue;
				surface.Neighbours = _neighbours[i].Select( n => new PlaneMaterial.Source( _sectorComponents[n],
					_sectors[n].FloorHeight, _sectors[n].CeilingHeight, PlaneMaterialPath( n, ceiling ), _sectors[n].Special ) ).ToArray();
			}

			foreach ( int n in _neighbours[i] )
			{
				if ( _sectorComponents[n] is { } dynamic ) sector.Neighbours.Add( dynamic );
				else sector.StaticNeighbours.Add( new Vector2( _sectors[n].FloorHeight, _sectors[n].CeilingHeight ) );
			}

			if ( _stairNext[i] >= 0 ) sector.StairNext = _sectorComponents[_stairNext[i]];

			var (ring, outer) = _donuts[i];
			if ( ring >= 0 )
			{
				sector.DonutRing = _sectorComponents[ring];
				var model = _sectors[outer];
				sector.DonutModel = new( _sectorComponents[outer], model.FloorHeight, model.CeilingHeight, PlaneMaterialPath( outer, false ), model.Special );
				sector.DonutRing.Floor.GetOrAddComponent<PlaneMaterial>().OriginalPath ??= PlaneMaterialPath( ring, false );
			}
		}
	}

	/// <summary>
	/// Walk lines get a trigger volume straddling the line; switch, door and gun lines one just in front
	/// of the wall, so pressing the wall presses the switch.
	/// </summary>
	private void BuildLines()
	{
		System.Linq.ILookup<int, int> exits = null;
		for ( int i = 0; i < _lines.Count; i++ )
		{
			var special = _lineSpecials[i];
			if ( special is null || special.Trigger == LineTrigger.None ) continue;

			var line = _lines[i];
			if ( special.UsesTag && line.Tag == 0 ) continue;

			int front = SectorOf( i, true );
			int back = SectorOf( i, false );
			if ( front < 0 ) continue;
			if ( special.Trigger == LineTrigger.Push && (back < 0 || _sectorComponents[back] is null) ) continue;

			var v1 = _vertexes[line.StartVertex];
			var v2 = _vertexes[line.EndVertex];
			var a = World( v1.X, v1.Y, 0 );
			var b = World( v2.X, v2.Y, 0 );

			float length = (b - a).Length;
			if ( length <= 0f ) continue;

			var direction = (b - a) / length;
			var normal = new Vector3( direction.y, -direction.x, 0 );

			float floor = _floorRange[front].Min;
			float ceiling = _ceilingRange[front].Max;
			if ( back >= 0 )
			{
				floor = MathF.Min( floor, _floorRange[back].Min );
				ceiling = MathF.Max( ceiling, _ceilingRange[back].Max );
			}

			bool walk = special.Trigger == LineTrigger.Walk;
			float depth = (walk ? WalkTriggerDepth * 2 : UseTriggerDepth) * _scale;
			var center = (a + b) * 0.5f + (walk ? Vector3.Zero : normal * depth * 0.5f);
			center.z = (floor + ceiling) * 0.5f * _scale;

			var go = new GameObject( true, $"Line {i} ({special.Trigger} {special.Action})" ) { Parent = Root };
			go.WorldPosition = center;
			go.WorldRotation = Rotation.FromYaw( MathX.RadianToDegree( MathF.Atan2( direction.y, direction.x ) ) );

			var box = go.AddComponent<BoxCollider>();
			box.IsTrigger = special.Trigger is not LineTrigger.Shoot;
			box.Scale = new Vector3( length, depth, MathF.Max( 1f, ceiling - floor ) * _scale );

			var component = go.AddComponent<SpecialLine>();
			component.Index = i;
			component.Definition = special;
			component.Tag = line.Tag;
			if ( stairChains.TryGetValue( i, out var chains ) )
				foreach ( var chain in chains ) go.AddComponent<Staircase>().Steps = chain.Select( n => _sectorComponents[n] ).ToArray();
			if ( special.Action == SectorAction.ElevatorToFloor ) component.Front = _sectorComponents[front];
			if ( special.Action != SectorAction.FloorLowerAndChange && LineSpecials.ChangesFlat( special.Action, special.Amount ) )
			{
				bool changesCeiling = special.Action == SectorAction.GeneralizedPlane && new SectorMoves.Plane( special.Amount ).Ceiling;
				component.Front = _sectorComponents[front];
				component.FrontMaterial = PlaneMaterialPath( front, changesCeiling );
				component.FrontSpecial = _sectors[front].Special;
			}
			component.MonstersTelefrag = component.FrontOnly && Map.Name == "MAP30";
			if ( special.Action is SectorAction.SilentTeleport or SectorAction.LineTeleport )
			{
				component.Front = _sectorComponents[front];
				component.EntryFloorOffsets = new Vector2( _sectors[front].FloorHeight, _sectors[back >= 0 ? back : front].FloorHeight ) * _scale - new Vector2( center.z );
			}
			if ( special.Action == SectorAction.LineTeleport )
			{
				exits ??= Enumerable.Range( 0, _lines.Count )
					.Where( n => _lines[n].Id != 0 && SectorOf( n, true ) >= 0 && SectorOf( n, false ) >= 0 )
					.ToLookup( n => _lines[n].Id );
				foreach ( int n in exits[line.Tag] )
				{
					if ( n == i ) continue;
					var target = _lines[n];
					var first = _vertexes[target.StartVertex];
					var last = _vertexes[target.EndVertex];
					int right = SectorOf( n, true ), left = SectorOf( n, false );
					var exit = go.AddComponent<LineTeleportExit>();
					exit.Start = World( first.X, first.Y, _sectors[right].FloorHeight );
					exit.End = World( last.X, last.Y, _sectors[left].FloorHeight );
					exit.Front = _sectorComponents[right];
					exit.Back = _sectorComponents[left];
					exit.Reversed = line.Special is >= 262 and <= 265;
					break;
				}
			}
			component.Back = back >= 0 ? _sectorComponents[back] : null;
			component.Start = a;
			component.End = b;
			component.SwitchSound = LoadSound( "DSSWTCHN" );
			if ( special.Action is SectorAction.Exit or SectorAction.SecretExit )
				component.DestinationMap = ExitDestination( special.Action == SectorAction.SecretExit );
			component.ExitSwitchSound = LoadSound( "DSSWTCHX" );

			if ( _switches.TryGetValue( i, out var face ) ) component.Switch = face.Surface;
		}
	}

	/// <summary>
	/// A trigger volume over every floor triangle of each damaging sector, sharing one
	/// <see cref="DamageFloor"/>. Floors that move carry their volumes with them.
	/// </summary>
	private void BuildPainFloors()
	{
		const float Height = 16f; // map units above the floor that still count as standing on it

		for ( int i = 0; i < _sectors.Count; i++ )
		{
			float damage = SectorSpecials.Damage( _sectors[i].Special );
			bool mutable = _actions[i]?.Any( a => a.Action is SectorAction.FloorLowerAndChange or SectorAction.FloorRaise24AndChange
				|| (a.Action == SectorAction.GeneralizedPlane && (a.Amount & 0xc00) == 0xc00) ) == true;
			if ( (damage <= 0f && !mutable) || _polygons[i] is null ) continue;

			float floor = _sectors[i].FloorHeight;
			var parent = _dynamic[i] ? _sectorGeometry[i].Floor.Object : Root;
			var origin = _dynamic[i] ? parent.WorldPosition : Vector3.Zero;

			var go = new GameObject( true, $"Damage {i}" ) { Parent = parent };
			go.WorldPosition = origin;

			foreach ( var polygon in _polygons[i] )
			{
				var hull = go.AddComponent<HullCollider>();
				hull.Type = HullCollider.PrimitiveType.Points;
				hull.Points = polygon.SelectMany( p => (Vector3[])[World( p.X, p.Y, floor ) - origin, World( p.X, p.Y, floor + Height ) - origin] ).ToList();
				hull.IsTrigger = true;
			}

			bool exits = _sectors[i].Special == (int)SectorSpecial.ExitDamage20;
			DamageFloor hazard = exits || mutable ? go.AddComponent<ExitDamageFloor>() : go.AddComponent<DamageFloor>();
			hazard.Damage = damage;
			hazard.ExitsLevel = exits;
			if ( exits || mutable )
				hazard.DestinationMap = ExitDestination( false );
			if ( _sectorComponents[i] is { } sector ) sector.Hazard = hazard;
			go.Enabled = damage > 0;
		}
	}
}
