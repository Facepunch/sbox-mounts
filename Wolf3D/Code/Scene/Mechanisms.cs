using Sandbox;
using System;
using System.Collections.Generic;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

/// <summary>One source clock per loaded level. Only the host advances collision state.</summary>
public sealed partial class WolfWorld : Component
{
	[Property] public List<SlidingDoor> Doors { get; set; } = [];
	[Property] public List<Pushwall> Secrets { get; set; } = [];
	internal Pushwall Moving { get; set; }
	int last;
	int levelTics;
	[Sync( SyncFlags.FromHost )] public bool Completed { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool SecretExit { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CompletionBonus { get; private set; }
	[Sync( SyncFlags.FromHost )] public int CompletionTics { get; private set; }

	// TriggerLevelComplete. The host can continue once the result is visible.
	// Read the map's existing shared owners once. Cleared corpses still have DOS actors.
	internal void FinishFloor( PlayerController user, bool crossing = false, bool spearPickup = false )
	{
		if ( !Networking.IsHost || Simulation == null || !kits.ContainsKey( user ) ||
			user.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) return;
		if ( Completed )
		{
			// Reopen expired stats at the switch without awarding the bonus again.
			if ( !crossing && !spearPickup && Time.Now >= ShowUntil ) ShowUntil = Time.Now + 8;
			return;
		}
		int cell = Index( user.WorldPosition );
		if ( cell < 0 ) return;
		if ( crossing )
		{
			if ( !Simulation.ExitAt( cell, user.WorldPosition.z - WorldPosition.z ) ) return;
		}
		else if ( !spearPickup && (Facing( user.EyeAngles.yaw ) & 1) != 0 ) return;
		bool victory = !Spear && (crossing || FloorNumber == 9);
		CompleteFloor( victory, !victory && Simulation.Map[cell] == 107, user.WorldPosition, spearPickup );
	}

	// An authored boss death is a floor event even when no player is alive.
	void FinishBoss( WolfEnemy boss, GameObject attacker = null )
	{
		if ( !Networking.IsHost || Completed || Portable || boss.Actor.Free ) return;
		var listener = attacker.IsValid() ? attacker.GetComponentInParent<PlayerController>() : null;
		if ( !listener.IsValid() && controllers.Count > 0 ) listener = controllers[0];
		CompleteFloor( true, false, listener.IsValid() ? listener.WorldPosition : boss.WorldPosition, false );
	}

	void CompleteFloor( bool victory, bool secretExit, Vector3 origin, bool spearPickup )
	{
		int killed = Simulation.RemovedPlacements, placed = killed, found = 0, taken = 0, treasure = 0;
		foreach ( var actor in Simulation.Actors )
		{
			if ( actor.Transformed || actor.Free ) continue;
			placed++;
			if ( actor.Health <= 0 ) killed++;
		}
		foreach ( var wall in Secrets ) if ( wall.IsValid() && wall.Activated ) found++;
		foreach ( var item in Bonuses )
		{
			if ( !item.IsValid() || item.Catalogue || item.Item is < 29 or > 33 ) continue;
			treasure++;
			if ( item.Taken ) taken++;
		}
		Victory = victory;
		SecretExit = secretExit;
		KillRatio = Counts( killed, placed );
		SecretRatio = Counts( found, Secrets.Count );
		TreasureRatio = Counts( taken, treasure );
		ShowUntil = Time.Now + 8;
		CompletionTics = levelTics;
		CompletionBonus = Victory ? 0 : FloorBonus( MapSlot, levelTics, killed, placed, found, Secrets.Count, taken, treasure, Spear );
		Completed = true;
		int cue = Spear ? spearPickup ? 39 : 22 : 30;
		if ( Victory )
		{
			PlayCue( cue, origin );
			return;
		}
		foreach ( var p in controllers )
		{
			if ( !p.IsValid() || !kits.TryGetValue( p, out var kit ) ) continue;
			kit.State.Points( CompletionBonus );
			PlayCue( cue, p.WorldPosition );
		}
	}

	static int HostTick => (int)MathF.Floor( Time.Now * 70 );
	protected override void OnStart()
	{
		last = HostTick;
		if ( !Application.IsHeadless && (Portable || Enemies.Count > 0) ) PrepareEncounter();
		PreparePortable();
		if ( Networking.IsHost && !string.IsNullOrEmpty( Planes ) )
		{
			ReadArrivals();
			if ( Spear && MapSlot == 20 ) Keys = 1;
			StartEnemies();
		}
	}
	internal void PreparePortable()
	{
		if ( Networking.IsHost && Portable && Simulation == null )
		{
			Simulation = new DosWorld( Math.Clamp( Difficulty, 0, 3 ), DateTime.UtcNow.Millisecond / 10, Spear );
			Simulation.Voice = Voice;
			StartHearing();
		}
	}
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		int tick = HostTick;
		int elapsed = Math.Clamp( tick - last, 0, 10 );
		last = tick;
		if ( elapsed == 0 ) return;
		if ( !Completed ) levelTics += elapsed;
		foreach ( var door in Doors )
			if ( door.IsValid() && door.NeedsStep ) door.Step( elapsed );
		if ( Moving.IsValid() ) Moving.Step( elapsed );
		if ( Simulation != null ) StepEnemies( elapsed );
	}

	internal bool Occupied( Vector3 center, float x, float y )
	{
		if ( Simulation?.Reserved( Index( center ) ) == true ) return true;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var p = player.WorldPosition - center;
			if ( p.x < -x || p.x >= x || p.y < -y || p.y >= y ) continue;
			var bounds = player.GameObject.GetBounds();
			if ( bounds.Maxs.z > center.z && bounds.Mins.z < center.z + Height ) return true;
		}
		return false;
	}

	internal bool Blocked( Vector3 point )
	{
		var local = point - WorldPosition;
		if ( local.x < 0 || local.y < 0 || local.x >= 64 * Tile || local.y >= 64 * Tile ) return true;
		foreach ( var door in Doors )
			if ( door.IsValid() && door.WorldPosition.Distance( point ) < Tile / 2 ) return true;
		foreach ( var wall in Secrets )
			if ( wall.IsValid() && wall.WorldPosition.Distance( point ) < Tile / 2 ) return true;
		if ( Occupied( point, Tile / 2, Tile / 2 ) ) return true;
		// Probe only the static map boxes. Loose Sandbox props don't occupy DOS tiles.
		return Scene.Trace.Ray( point + Vector3.Up * (Height + 4), point + Vector3.Up * 4 )
			.WithTag( "wolf3dsolid" ).Run().Hit;
	}
}

public abstract class MapUse : Component, Component.IPressable
{
	[Property] public WolfWorld World { get; set; }
	protected abstract void Operate( PlayerController player );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.IsValid() ? e.Source.GameObject.GetComponentInParent<PlayerController>() : null;
		if ( !player.IsValid() || !World.IsValid() ) return false;
		if ( Networking.IsHost ) Operate( player );
		else RequestUse( player.GameObject );
		return true;
	}

	[Rpc.Host]
	void RequestUse( GameObject user )
	{
		if ( !World.IsValid() || !user.IsValid() || user.Network.Owner != Rpc.Caller ) return;
		var player = user.GetComponent<PlayerController>();
		var box = GetComponent<BoxCollider>( true );
		if ( !player.IsValid() || !box.IsValid() || !box.Enabled ) return;
		var point = box.FindClosestPoint( player.EyePosition );
		if ( point.Distance( player.EyePosition ) > player.ReachLength ) return;
		var hit = Scene.Trace.Ray( player.EyePosition, point ).IgnoreGameObjectHierarchy( user ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && hit.GameObject != GameObject ) return;
		Operate( player );
	}
}

public sealed class ElevatorSwitch : MapUse
{
	protected override void Operate( PlayerController player ) => World.FinishFloor( player );
}

public sealed class SlidingDoor : MapUse
{
	[Property] public GameObject Panel { get; set; }
	[Property] public int Lock { get; set; }
	[Property] public Vector3 Slide { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )] public int Position { get; private set; }
	int direction, hold;
	internal bool NeedsStep => direction != 0 || Position != 0;
	internal void Open()
	{
		if ( Position == 65535 ) { direction = 0; hold = 0; Apply( Position, Position ); }
		else direction = 1;
	}

	protected override void OnStart() => Apply( 0, Position );

	void Apply( int previous, int value )
	{
		if ( !Panel.IsValid() ) return;
		Panel.LocalPosition = Slide * (value / 65535f);
		Panel.Enabled = value != 65535;
		var box = GetComponent<BoxCollider>( true );
		if ( box.IsValid() ) box.Enabled = value != 65535;
	}

	protected override void Operate( PlayerController player )
	{
		if ( !CanUse( Lock, World.Keys ) ) { World.PlayEffect( 6, player.WorldPosition ); return; }
		if ( direction < 0 || (direction == 0 && Position == 0) ) Open();
		else if ( Position == 65535 ) Close();
	}

	void Close()
	{
		const float half = Tile / 2, margin = Tile * 0x5800 / 65536;
		bool vertical = Slide.y != 0;
		if ( World.Occupied( WorldPosition, vertical ? half + margin : half, vertical ? half : half + margin ) ) return;
		direction = -1;
		World.PlayCue( 2, WorldPosition );
		GetComponent<BoxCollider>( true ).Enabled = true;
	}

	internal void Step( int tics )
	{
		if ( direction == 0 )
		{
			hold += tics;
			if ( hold >= 300 ) Close();
			return;
		}
		if ( direction < 0 && World.Occupied( WorldPosition, Tile / 2, Tile / 2 ) ) direction = 1;
		if ( Position == 0 && direction > 0 ) World.PlayCue( 3, WorldPosition );
		Position = Math.Clamp( Position + direction * (tics << 10), 0, 65535 );
		World.Simulation?.Door( World.Index( WorldPosition ), Position );
		if ( Position is 0 or 65535 ) { direction = 0; hold = 0; }
	}
}

public sealed class Pushwall : MapUse
{
	[Property] public Vector3 Origin { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Move ) )] public Vector3 Travel { get; private set; }
	int state, crossed;
	internal bool Activated => state != 0;
	Vector3 step;

	protected override void OnStart() => Move( default, Travel );
	void Move( Vector3 previous, Vector3 value ) => LocalPosition = Origin + value;

	protected override void Operate( PlayerController player )
	{
		if ( state != 0 || World.Moving.IsValid() ) return;
		step = Facing( player.EyeAngles.yaw ) switch
		{
			0 => Vector3.Forward * Tile,
			1 => Vector3.Left * Tile,
			2 => Vector3.Backward * Tile,
			_ => Vector3.Right * Tile
		};
		if ( World.Blocked( WorldPosition + step ) ) return;
		state = 1;
		World.Moving = this;
		World.PlayCue( World.Spear ? 13 : 15, player.WorldPosition );
		World.Simulation?.Push( World.Index( WorldPosition + step ), -1 );
	}

	internal void Step( int tics )
	{
		int previous = state;
		state += tics;
		if ( state / 128 != previous / 128 )
		{
			crossed++;
			var vacated = World.WorldPosition + Origin + step * (crossed - 1);
			World.Simulation?.Push( World.Index( vacated ), World.Index( vacated - step ) );
			if ( state > 256 || World.Blocked( World.WorldPosition + Origin + step * (crossed + 1) ) )
			{
				Travel = step * crossed;
				World.Moving = null;
				return;
			}
			World.Simulation?.Push( World.Index( vacated + step * 2 ), -1 );
		}
		Travel = step * (crossed + (state % 128) / 128f);
	}
}
