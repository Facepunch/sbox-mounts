using Sandbox;
using System;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	Goldstern encounter;
	BlakeActor goldstern;
	Func<int, bool> visibleSite, closeSite;

	void StartEncounter()
	{
		encounter = new Goldstern( Areas.Map, MapSlot, Time.Now, Pick );
		if ( encounter.Sites.Count == 0 ) return;
		visibleSite = SiteVisible;
		closeSite = SiteClose;
	}

	static Vector3 Site( int cell ) => new( (cell % 64 + .5f) * Tile, (cell / 64 + .5f) * Tile, 32 );

	bool SiteVisible( int cell )
	{
		var pos = WorldPosition + Site( cell );
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( p.GetComponentInParent<IDamageable>() is { Health: > 0 } &&
				!Scene.Trace.Ray( pos, p.EyePosition ).WithTag( "world" ).Run().Hit ) return true;
		return false;
	}

	bool SiteClose( int cell )
	{
		var pos = WorldPosition + Site( cell );
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( p.GetComponentInParent<IDamageable>() is { Health: > 0 } &&
				(p.WorldPosition - pos).LengthSquared <= Tile * Tile ) return true;
		return false;
	}

	void StepEncounter()
	{
		if ( visibleSite == null ) return;
		int cell = encounter.Poll( Time.Now, visibleSite, closeSite, Pick );
		if ( cell < 0 ) return;
		var actor = AddActor( new( cell, "goldstern", 0, false, false, -1, -1, false ), Site( cell ) );
		if ( !actor.GameObject.NetworkSpawn( true, null ) )
		{
			actor.GameObject.Destroy();
			return;
		}
		if ( !IsValid || !actor.IsValid() ) return;
		goldstern = actor;
		encounter.Spawned();
	}

	internal void WarpAway( BlakeActor actor, PlayerController attacker )
	{
		if ( actor != goldstern ) return;
		goldstern = null;
		encounter.Killed( Time.Now, Pick );
		if ( MapSlot % 15 == 9 && attacker.IsValid() && (Cards & Supplies.Card( "gold" )) == 0 )
			Drop( 36, actor.WorldPosition + Vector3.Up * 2 );
	}
}
