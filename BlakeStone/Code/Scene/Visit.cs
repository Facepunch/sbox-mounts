using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	sealed class Visit
	{
		internal Areas.Snapshot Map;
		internal FloorStats Score;
		internal BlakeDoor.Snapshot[] Doors;
		internal Dictionary<int, Pushwall.Snapshot> Walls = [];
		internal Dictionary<int, int> Stock = [];
		internal BarrierPhase[] Fields;
		internal bool[] Lights, Switches;
		internal BlakeEnvironment.Snapshot[] Effects;
		internal (int Delay, int Active)[] Outlets;
		internal int Site, Boss;
		internal bool Locked, Appeared;
		internal double Until;
		internal readonly List<BlakeActor.SavedActor> Actors = [];
		internal readonly List<int> Taken = [];
		internal readonly List<(int Index, Vector3 Position)> Drops = [];
		internal readonly List<ShotState> Shots = [];
	}

	internal static Guid PlayerId( Component p ) => p is PlayerController && p.IsValid()
		? (p.Network.Owner ?? Connection.Local)?.Id ?? Guid.Empty : Guid.Empty;
	internal static Guid PlayerId( GameObject o ) => o.IsValid() ? PlayerId( o.GetComponentInParent<PlayerController>() ) : Guid.Empty;
	internal PlayerController ResolvePlayer( Guid id )
	{
		if ( id == Guid.Empty ) return null;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( PlayerId( p ) == id ) return p;
		return null;
	}

	static int CellOf( Component c ) => Cell( c.LocalPosition.y ) * 64 + Cell( c.LocalPosition.x );

	void ConnectCircuits()
	{
		// Circuit IDs depend on first registration across all visited floors.
		var switches = new Dictionary<int, int>();
		var fields = new Dictionary<int, int>();
		circuits.Connect( Areas.Map, switches, fields );
		foreach ( var sw in Switches )
		{
			sw.Code = switches[sw.Cell];
			if ( sw.Code >= 0 ) sw.Darkened = !circuits.Enabled( sw.Code );
		}
		foreach ( var b in Barriers ) b.Code = fields[CellOf( b )];
	}

	Visit CaptureFloor()
	{
		var visit = new Visit
		{
			Map = Areas.Save(),
			Score = Stats,
			Doors = Doors.Select( door => door.Save() ).ToArray(),
			Lights = Lights.Select( light => light.Alerted ).ToArray(),
			Switches = Switches.Select( sw => sw.Darkened ).ToArray(),
			Fields = Barriers.Select( field => field.Save() ).ToArray(),
			Effects = EnvironmentObjects.Select( e => e.Save() ).ToArray(),
			Outlets = outlets.Select( o => (o.Delay, o.Active) ).ToArray(),
			Site = encounter.Last,
			Locked = encounter.Locked,
			Appeared = encounter.Appeared,
			Until = encounter.Until - Time.Now,
			Boss = -1
		};
		foreach ( var wall in Scene.GetAllComponents<Pushwall>() )
			if ( wall.World == this && wall.Activated && wall.GameObject.Parent == GameObject )
				visit.Walls[wall.Y * 64 + wall.X] = wall.Save();
		foreach ( var m in Scene.GetAllComponents<Concession>() )
			if ( m.World == this && m.GameObject.Parent == GameObject ) visit.Stock[CellOf( m )] = m.Stock;
		// BStoneCaptureReference assigns IDs only to items that will return.
		// Catalogue items and optional drops may be interleaved with real drops.
		var items = new Dictionary<BlakeObject, int>();
		int bonus = 0;
		for ( int i = 0; i < Bonuses.Count; i++ )
		{
			var item = Bonuses[i];
			if ( !item.IsValid() || item.Catalogue || item.RuntimeDrop ) continue;
			if ( item.Taken ) visit.Taken.Add( bonus );
			items[item] = bonus++;
		}
		foreach ( var item in Scene.GetAllComponents<BlakeObject>() )
		{
			if ( item.World != this || !item.RuntimeDrop || item.Taken || item.Catalogue || item.OptionalDrop || item.GameObject.IsDestroyed ) continue;
			if ( Placement.Lookup( item.Index ).Kind == StaticKind.Bonus ) items[item] = bonus++;
			visit.Drops.Add( (item.Index, item.WorldPosition - WorldPosition) );
		}

		var ids = new Dictionary<GameObject, int>();
		foreach ( var a in Actors )
		{
			if ( !a.IsValid() || a.Catalogue || a.GameObject.IsDestroyed ) continue;
			if ( a == goldstern ) visit.Boss = visit.Actors.Count;
			ids[a.GameObject] = visit.Actors.Count;
			visit.Actors.Add( a.Capture( items, a.SourceOutlet == null ? -1 : outlets.IndexOf( a.SourceOutlet ) ) );
		}
		int Id( GameObject o ) => o.IsValid() ? ids.GetValueOrDefault( o, -1 ) : -1;
		foreach ( var g in projectiles )
		{
			int actor = Id( g.Owner );
			var owner = PlayerId( g.Owner );
			if ( actor < 0 && owner == Guid.Empty ) continue;
			float now = g.Paused ? g.PauseAt : Time.Now;
			visit.Shots.Add( new( actor, owner, PlayerId( g.Target ), PlayerId( g.Reflector ),
				g.Reflected, g.Alien, g.Origin - WorldPosition, g.Position - WorldPosition, g.Direction,
				now - g.Born, now - g.Updated ) );
		}
		return visit;
	}

	void RestoreFloor( Visit visit )
	{
		Areas.Restore( visit.Map );
		Stats = visit.Score;
		for ( int i = 0; i < Doors.Count; i++ ) Doors[i].Restore( visit.Doors[i] );
		foreach ( var wall in Scene.GetAllComponents<Pushwall>() )
			if ( wall.World == this && visit.Walls.TryGetValue( wall.Y * 64 + wall.X, out var state ) ) wall.Restore( state );
		foreach ( var m in Scene.GetAllComponents<Concession>() )
			if ( m.World == this && visit.Stock.TryGetValue( CellOf( m ), out int stock ) ) m.Stock = stock;
		foreach ( int i in visit.Taken ) Bonuses[i].Taken = true;
		foreach ( var item in visit.Drops ) Drop( item.Index, WorldPosition + item.Position );
		for ( int i = 0; i < Barriers.Count; i++ ) Barriers[i].Restore( visit.Fields[i] );
		for ( int i = 0; i < Lights.Count; i++ ) Lights[i].Alerted = visit.Lights[i];
		for ( int i = 0; i < Switches.Count; i++ ) Switches[i].Darkened = visit.Switches[i];
		for ( int i = 0; i < EnvironmentObjects.Count; i++ ) EnvironmentObjects[i].Restore( visit.Effects[i] );
		for ( int i = 0; i < outlets.Count; i++ ) (outlets[i].Delay, outlets[i].Active) = visit.Outlets[i];
		encounter.Last = visit.Site;
		encounter.Locked = visit.Locked;
		encounter.Appeared = visit.Appeared;
		encounter.Until = Time.Now + visit.Until;
		foreach ( var row in visit.Actors )
		{
			var a = AddActor( row.Spawn, row.Position );
			a.Restore( row, row.Outlet < 0 ? null : outlets[row.Outlet] );
			if ( !a.GameObject.NetworkSpawn( true, null ) ) a.GameObject.Destroy();
		}
		if ( visit.Boss >= 0 ) goldstern = Actors[visit.Boss];
		resume = visit;
	}

	Visit resume;
	internal sealed record ShotState( int Actor, Guid Owner, Guid Target, Guid Reflector, bool Reflected,
		AlienShot Alien, Vector3 Origin, Vector3 Position, Vector3 Direction, float Age, float Elapsed );

	// Scene startup precedes the Sandbox spawn callback. Rebind by connection,
	// never by a reference to a player or a weapon on the departed floor.
	void ResumeFloor()
	{
		if ( !Scene.GetAllComponents<PlayerController>().Any() ) return;
		var visit = resume;
		resume = null;
		for ( int i = 0; i < visit.Actors.Count; i++ ) Actors[i].RestoreTargets( visit.Actors[i] );
		foreach ( var row in visit.Shots )
		{
			var owner = row.Actor >= 0 ? Actors[row.Actor].GameObject : ResolvePlayer( row.Owner )?.GameObject;
			if ( !owner.IsValid() ) continue;
			Launch( owner, owner, WorldPosition + row.Position, row.Direction, ResolvePlayer( row.Target ), row.Alien );
			var shot = projectiles[^1];
			shot.Origin = WorldPosition + row.Origin;
			shot.Born -= row.Age;
			shot.Updated -= row.Elapsed;
			shot.Reflected = row.Reflected;
			shot.Reflector = ResolvePlayer( row.Reflector )?.GameObject;
		}
	}
}