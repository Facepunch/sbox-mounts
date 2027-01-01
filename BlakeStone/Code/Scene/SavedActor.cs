using Sandbox;
using System;
using System.Collections.Generic;

namespace BlakeStone;

public sealed partial class BlakeActor
{
	// Floor-local values only. PatrolPath and Conversation contain no engine
	// references and move to the next instance of this actor on return.
	internal sealed record SavedActor(
		ActorSpawn Spawn, Vector3 Position, float Yaw, string State, float Age, float Health, int Max,
		bool Solid, bool Child, bool Barrier, bool Fighting, bool Friendly, bool Informant,
		bool Exploded, bool Victory, int Crate, int Wounds, double Recover, double Egg, double Cleanup,
		double Last, double Next, double Turn, int Fired, bool Mode, int Repeats, float Ammo,
		Vector3? Memory, Vector3? Escape, int Door, int Goody, Vector3 Previous, Vector3 Sticky, double Expires,
		PatrolPath Path, Conversation Talk, Sphere.Snapshot? Sphere, int Outlet,
		Guid Pending, double Reaction, Guid Retained, Guid Turret, Guid Killer );

	bool restored;
	internal SavedActor Capture( Dictionary<BlakeObject, int> items, int outlet )
	{
		double t = Time.Now;
		return new( new( Cell, Kind, (int)Yaw, Patrol, Ambush, Parameter, Contents, FixedTurret ),
			Position, Yaw, State, Time.Now - Epoch, Health, maximum,
			Solid, ChildSpawn, BarrierDamage, fighting, friendly, informant,
			exploded, victoryPending, CrateTime, wounds, recover - t, egg, cleanupAt - t,
			last - t, next - t, turn, fired, shootMode, repeats, ammo,
			memory, escape, previousDoor, goody.IsValid() ? items.GetValueOrDefault( goody, -1 ) : -1,
			previousDir, sticky, expires - t, path, Conversation, sphere?.Save( t ), outlet,
			BlakeWorld.PlayerId( pending ), reaction - t, BlakeWorld.PlayerId( retained ),
			BlakeWorld.PlayerId( turretTarget ), BlakeWorld.PlayerId( killer ) );
	}

	internal void Restore( SavedActor s, Outlet outlet )
	{
		restored = true;
		double t = Time.Now;
		Yaw = s.Yaw;
		State = s.State;
		Epoch = Time.Now - s.Age;
		Health = s.Health;
		maximum = s.Max;
		Solid = s.Solid;
		ChildSpawn = s.Child;
		BarrierDamage = s.Barrier;
		fighting = s.Fighting;
		friendly = s.Friendly;
		informant = s.Informant;
		exploded = s.Exploded;
		victoryPending = s.Victory;
		CrateTime = s.Crate;
		wounds = s.Wounds;
		recover = t + s.Recover;
		egg = s.Egg;
		cleanupAt = t + s.Cleanup;
		last = t + s.Last;
		next = t + s.Next;
		turn = s.Turn;
		fired = s.Fired;
		shootMode = s.Mode;
		repeats = s.Repeats;
		ammo = s.Ammo;
		memory = s.Memory;
		escape = s.Escape;
		previousDoor = s.Door;
		if ( (uint)s.Goody < World.Bonuses.Count ) goody = World.Bonuses[s.Goody];
		previousDir = s.Previous;
		sticky = s.Sticky;
		expires = t + s.Expires;
		path = s.Path;
		Conversation = s.Talk;
		if ( s.Sphere is { } data )
			sphere = new Sphere( Kind, data, t, World.IsWallAtTile, static n => Game.Random.Int( 0, n - 1 ) );
		SourceOutlet = outlet;
		reaction = t + s.Reaction;
	}

	internal void RestoreTargets( SavedActor s )
	{
		pending = World.ResolvePlayer( s.Pending );
		retained = World.ResolvePlayer( s.Retained );
		turretTarget = World.ResolvePlayer( s.Turret );
		killer = World.ResolvePlayer( s.Killer )?.GameObject;
	}
}