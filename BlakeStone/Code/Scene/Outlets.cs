using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	internal Outlet SourceOutlet;
	void ReleaseOutlet()
	{
		if ( SourceOutlet == null ) return;
		SourceOutlet.Active = Math.Max( 0, SourceOutlet.Active - 1 );
		SourceOutlet = null;
	}
}

public sealed partial class BlakeWorld
{
	List<Outlet> outlets;
	int outletStamp;

	void StartOutlets()
	{
		outletStamp = (int)Math.Floor( Time.Now * 70d );
		outlets = Outlet.Scan( Areas.Map );
		foreach ( var outlet in outlets ) outlet.Reset( Pick );
	}

	bool CanEmit( int x, int y, Vector3 pos )
	{
		foreach ( var actor in Actors )
		{
			if ( !actor.IsValid() || actor.Health <= 0 || !actor.Solid ) continue;
			var p = actor.Position;
			if ( p.z >= -4 && p.z < Height && Cell( p.x ) == x && Cell( p.y ) == y ) return false;
		}
		bool seen = false;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			var p = player.WorldPosition - WorldPosition;
			if ( p.z < -4 || p.z >= Height ) continue;
			if ( Math.Abs( Cell( p.x ) - x ) < 2 && Math.Abs( Cell( p.y ) - y ) < 2 ) return false;
			if ( seen ) continue;
			var d = (pos - p) / Tile;
			if ( Math.Abs( d.x ) <= 1.5f && Math.Abs( d.y ) <= 1.5f ) seen = true;
			else if ( !Outlet.WrongWay( player.EyeAngles.yaw, d.x, d.y ) )
				seen = !Scene.Trace.Ray( player.WorldPosition + Vector3.Up * 32, WorldPosition + pos + Vector3.Up * 32 )
					.WithAnyTags( "world", "bstone-wall" ).Run().Hit;
		}
		return seen || ByteRoll() >= 200;
	}

	void StepOutlets()
	{
		if ( outlets == null || outlets.Count == 0 ) return;
		int now = (int)Math.Floor( Time.Now * 70d ), elapsed = now - outletStamp;
		outletStamp = now;
		if ( elapsed <= 0 || !RecomputeAreas() ) return;
		ulong reached = 0;
		foreach ( var kit in players.Values ) reached |= kit.Reached;
		foreach ( var outlet in outlets )
		{
			if ( !outlet.Due( elapsed, Skill ) ) continue;
			int cell = outlet.Candidate( Areas, reached );
			if ( cell < 0 ) continue;
			int x = cell % 64, y = cell / 64;
			var pos = new Vector3( (x + .5f) * Tile, (y + .5f) * Tile, 0 );
			if ( !CanEmit( x, y, pos ) ) continue;
			var actor = AddActor( new( cell, "electroalien", 0, false, false, -1, -1, false ), pos.WithZ( 2 ) );
			actor.SourceOutlet = outlet;
			outlet.Active++;
			if ( !actor.GameObject.NetworkSpawn( true, null ) )
			{
				actor.GameObject.Destroy();
				continue;
			}
			if ( !IsValid || !actor.IsValid() ) return;
			PlayCue( 28, actor.WorldPosition );
			outlet.Reset( Pick );
			break;
		}
	}
}
