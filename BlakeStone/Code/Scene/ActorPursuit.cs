using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	internal TileSearch Search;
}

public sealed partial class BlakeActor
{
	Vector3? memory, escape, progress;
	List<int> route;
	int waypoint, destination, previousDoor = -1;
	double repath, sampled, blockedSince = -1;
	BlakeObject goody;
	bool waiting;

	static int Coord( float x ) => BlakeWorld.Cell( x );

	bool Walkable( int x, int y ) => !World.Blockers.Contains( y * 64 + x ) &&
		(DoorAt( x, y ) is { } d ? !d.Locked : World.Areas.Tile( x, y ) is not (>= 1 and <= 105));

	bool Settle()
	{
		foreach ( var other in World.Actors )
		{
			if ( other == this || !other.IsValid() || other.Health <= 0 ) continue;
			float width = (Def.Width + other.Def.Width) / 2;
			if ( (other.Position - Position).WithZ( 0 ).LengthSquared >= width * width ) continue;
			if ( blockedSince < 0 ) blockedSince = Time.Now;
			return Time.Now - blockedSince > 1;
		}
		blockedSince = -1;
		return false;
	}

	bool Follow( Vector3 goal, float dt )
	{
		if ( World.Portable ) return PhysicalPursuit( goal, dt, true );
		int sx = Coord( Position.x ), sy = Coord( Position.y ), gx = Coord( goal.x ), gy = Coord( goal.y );
		if ( sx == gx && sy == gy || Settle() ) return true;
		if ( !progress.HasValue || (Position - progress.Value).WithZ( 0 ).LengthSquared >= 16 )
		{
			progress = Position;
			sampled = Time.Now;
		}
		int key = gx * 64 + gy;
		if ( route == null || waypoint >= route.Count || key != destination ||
			(Time.Now - sampled >= 1 && !waiting && Time.Now >= repath) )
		{
			repath = Time.Now + .5;
			var search = World.Search ??= new();
			search.Reset();
			foreach ( var a in World.Actors )
				if ( a != this && a.IsValid() && a.Health > 0 ) search.Occupy( Coord( a.Position.x ), Coord( a.Position.y ) );
			destination = key;
			waypoint = 0;
			route ??= [];
			if ( !search.Find( sx, sy, gx, gy, Walkable, route ) || route.Count == 0 ) return true;
		}
		int cell = route[waypoint];
		var delta = new Vector3( (cell / 64 + .5f) * Tile, (cell % 64 + .5f) * Tile, Position.z ) - Position;
		if ( delta.LengthSquared <= 1 ) return ++waypoint >= route.Count;
		Sweep( delta.Normal, Math.Min( Def.Speed * Def.ChaseFactor * dt, delta.Length ), true );
		Face( delta, dt );
		Enter( "chase" );
		return false;
	}

	static int Heal( int item ) => item switch { 42 => 8, 44 => 12, 40 => 2, 75 => 8, 76 => 8, _ => 0 };

	Vector3? SmartGoal()
	{
		bool empty = ammo == 0, hurt = Health <= maximum / 2;
		if ( informant ) return null;
		bool fleeing = Conversation?.Asked == true && !empty && !hurt;
		if ( !empty && !hurt && !fleeing )
		{
			goody = null;
			return escape = null;
		}
		int area = Area( Position );
		bool separate = true;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( SourcePlayer( player ) && Area( player.WorldPosition - World.WorldPosition ) == area ) { separate = false; break; }
		if ( separate && !World.VisiblePlayer( WorldPosition ) )
		{
			if ( empty ) ammo = 8;
			if ( hurt ) Health += 10;
			return null;
		}
		// SourceSmartGoal clears the flag for the next decision, still fleeing this tick.
		if ( fleeing && Roll() < 128 ) Conversation.Asked = false;
		if ( !goody.IsValid() || goody.Taken )
		{
			goody = null;
			if ( !fleeing ) foreach ( var item in World.Bonuses )
			{
				if ( !item.IsValid() || item.Catalogue || item.Taken || !(empty && item.Index is 26 or 31 || hurt && Heal( item.Index ) > 0) ) continue;
				if ( Area( item.WorldPosition - World.WorldPosition ) != area ) continue;
				goody = item;
				break;
			}
		}
		if ( goody.IsValid() )
		{
			var pos = goody.WorldPosition - World.WorldPosition;
			if ( BlakeWorld.Distance( Position, pos ) != 0 ) return pos;
			if ( empty && goody.Index is 26 or 31 ) { ammo = 8; goody.Collect(); }
			else if ( hurt && Heal( goody.Index ) > 0 ) { Health += Heal( goody.Index ); goody.Collect(); }
			goody = null;
			return escape = null;
		}
		if ( escape.HasValue )
		{
			if ( BlakeWorld.Distance( Position, escape.Value ) != 0 ) return escape;
			if ( Conversation != null ) Conversation.Asked = false;
		}
		Span<int> choices = stackalloc int[8];
		int count = 0;
		for ( int i = 0; i < World.Doors.Count && count < 8; i++ )
		{
			var door = World.Doors[i];
			if ( !door.IsValid() || door.Locked ) continue;
			int x = door.X, y = door.Y;
			if ( World.Areas.Number( x - 1, y, out _ ) == area || World.Areas.Number( x + 1, y, out _ ) == area ||
				World.Areas.Number( x, y - 1, out _ ) == area || World.Areas.Number( x, y + 1, out _ ) == area ) choices[count++] = i;
		}
		if ( count == 0 ) return escape = new Vector3( (Roll() < 128 ? 1.5f : 62.5f) * Tile, (Roll() < 128 ? 1.5f : 62.5f) * Tile, Position.z );
		int selected = Game.Random.Int( 0, count - 1 );
		if ( choices[selected] == previousDoor ) selected = (selected + 1) % count;
		previousDoor = choices[selected];
		return escape = (World.Doors[previousDoor].WorldPosition - World.WorldPosition).WithZ( Position.z );
	}
}
