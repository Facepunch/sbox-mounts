using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;
using static Wolf3D.ClassicMap;
using static Wolf3D.DosWorld;

namespace Wolf3D;

public sealed partial class WolfWorld : Component.IDamageable.IEvents
{
	[ConVar( "wolf3d_schabbs_mutant_transform" )] public static bool TransformMutants { get; set; } = true;
	[ConVar( "wolf3d_schabbs_mutant_max_corpses" )] public static int MutantLimit { get; set; } = 35;

	// sv_wolf3d_schabbs_mutant.lua. One ordered queue per map, including
	// living children. Removing a shooter retires only its own children.
	readonly List<(WolfEnemy Owner, WolfEnemy Child, Actor Cursor)> mutants = [];

	internal WolfEnemy AddEnemy( GameObject obj, DosWorld.Kind kind, int tile )
	{
		var npc = BuildEnemy( obj, kind, tile );
		npc.World = this;
		npc.FromSpear = Spear;
		Enemies.Add( npc );
		return npc;
	}
	internal static WolfEnemy BuildEnemy( GameObject obj, DosWorld.Kind kind, int tile )
	{
		var def = DosWorld.Profile( kind );
		var box = obj.AddComponent<BoxCollider>( false );
		box.Scale = new Vector3( def.Width, def.Width, Height * def.HeightScale );
		box.Center = Vector3.Up * (box.Scale.z / 2);
		box.Static = false;
		obj.Tags.Add( "wolfactor" );
		var npc = obj.AddComponent<WolfEnemy>();
		npc.Archetype = (int)kind;
		npc.SpawnTile = tile;
		return npc;
	}

	static bool Humanoid( BaseNpc npc )
	{
		var renderer = npc.GetComponentInChildren<SkinnedModelRenderer>();
		if ( renderer.IsValid() && renderer.Model != null )
			foreach ( var bone in renderer.Model.Bones.AllBones )
				if ( MutantRules.Biped( bone.Name ) ) return true;
		var hull = npc.GetComponent<BoxCollider>();
		var size = hull.IsValid() ? hull.Scale * npc.WorldScale : npc.GameObject.GetBounds().Size;
		return MutantRules.Proportions( size.x, size.y, size.z );
	}

	void NeedleHit( WolfMissile shot, DamageInfo info )
	{
		var victim = shot.Target;
		var owner = shot.Source.IsValid() ? shot.Source.GetComponent<WolfEnemy>() : null;
		var wolf = victim.GetComponent<WolfEnemy>();
		if ( wolf.IsValid() )
		{
			var pos = wolf.WorldPosition;
			int dir = wolf.Actor?.Facing ?? 0;
			bool eligible = TransformMutants && owner.IsValid() && owner.Actor.Type == DosWorld.Kind.Schabbs &&
				wolf.World == this && wolf.Health > 0 && wolf.Actor is { Boss: false, Dog: false };
			((IDamageable)wolf).OnDamage( info );
			if ( eligible && wolf.Health <= 0 )
			{
				wolf.GameObject.Destroy();
				SpawnMutant( owner, pos, dir );
			}
			return;
		}
		info.Tags.Add( "wolfneedle" );
		victim.GetComponentInParent<IDamageable>()?.OnDamage( info );
	}

	// The engine proposes death after damage mitigation, then confirms it.
	// Keep the marker on this hit only. No entity-wide pending flag survives
	// a cancellation or an unrelated kill.
	bool NeedleVictim( GameObject victim, DamageInfo info, out WolfEnemy owner )
	{
		owner = null;
		if ( !Networking.IsHost || !TransformMutants || !info.Tags.Contains( "wolfneedle" ) ||
			!info.Weapon.IsValid() || !victim.IsValid() || victim.GetComponentInParent<PlayerController>().IsValid() ) return false;
		owner = info.Weapon.GetComponent<WolfEnemy>();
		return owner.IsValid() && owner.World == this && owner.Actor?.Type == DosWorld.Kind.Schabbs &&
			victim.GetComponent<BaseNpc>() is { } npc && npc is not WolfNpcTarget && Humanoid( npc );
	}

	void IDamageable.IEvents.OnDying( IDamageable.DyingEvent e )
	{
		if ( e.Cancelled ) return;
		// GameManager.OnDeath requires a native killer before it records the
		// player's death. The next actor step releases unused identities.
		if ( Networking.IsHost && e.Instigator.IsValid() &&
			e.Instigator.GetComponent<WolfEnemy>() is { } killer && killer.World == this && killer.Actor != null )
			EnsureIdentity( killer );
		if ( NeedleVictim( e.Victim, e.DamageInfo, out _ ) ) e.CreateRagdoll = false;
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent e )
	{
		if ( !NeedleVictim( e.Victim, e.DamageInfo, out var owner ) ) return;
		var pos = e.Victim.WorldPosition;
		int facing = (int)MathF.Round( (e.Victim.WorldRotation.Yaw() - 180) / 45 ) & 7;
		if ( e.Ragdoll.IsValid() && e.Ragdoll != e.Victim ) e.Ragdoll.Destroy();
		SpawnMutant( owner, pos, facing );
	}

	bool ClearSpot( Vector3 pos )
	{
		if ( !Portable && Simulation.SpawnWall( Index( pos ) ) ) return false;
		var box = new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) );
		if ( Scene.Trace.Box( box, pos, pos ).WithTag( "world" ).WithoutTags( "wolfdecor" ).Run().StartedSolid ) return false;
		foreach ( var obj in Scene.FindInPhysics( box + pos ) )
			if ( obj.GetComponentInParent<BaseNpc>().IsValid() || obj.GetComponentInParent<PlayerController>().IsValid() ||
				obj.GetComponentInParent<WolfEnemy>().IsValid() ) return false;
		return true;
	}

	void SpawnMutant( WolfEnemy owner, Vector3 pos, int facing )
	{
		if ( !owner.IsValid() || !Portable && Index( pos ) < 0 ) return;
		if ( !ClearSpot( pos ) )
			foreach ( var offset in MutantRules.Offsets )
			{
				var test = pos + new Vector3( offset.X, offset.Y, 0 );
				if ( ClearSpot( test ) ) { pos = test; break; }
			}
		var local = pos - WorldPosition;
		if ( Portable || owner.Actor.Free )
		{
			var spawned = new GameObject( GameObject, true, "Mutant" ) { WorldPosition = pos, WorldRotation = Rotation.FromYaw( 180 + 45 * facing ) };
			var free = BuildEnemy( spawned, DosWorld.Kind.Mutant, -1 );
			BindFree( free, facing, true );
			spawned.NetworkSpawn( true, null );
			TrackMutant( owner, free, free.Actor );
			return;
		}
		var cursor = Simulation.AddMutant( (int)Math.Floor( (64 - local.x / (double)Tile) * F ),
			(int)Math.Floor( local.y / (double)Tile * F ), facing );
		if ( cursor == null ) return;
		var obj = new GameObject( GameObject, true, "Mutant" ) { WorldPosition = pos };
		var child = AddEnemy( obj, DosWorld.Kind.Mutant, cursor.Tile );
		child.Actor = cursor;
		actors.Add( cursor, child );
		child.Publish();
		obj.NetworkSpawn( true, null );
		TrackMutant( owner, child, cursor );
	}

	void TrackMutant( WolfEnemy owner, WolfEnemy child, Actor cursor )
	{
		mutants.Add( (owner, child, cursor) );
		RetireMutants();
		while ( MutantLimit > 0 && mutants.Count > MutantLimit ) RetireMutant( 0 );
	}

	void RetireMutants()
	{
		for ( int i = mutants.Count - 1; i >= 0; i-- )
			if ( !mutants[i].Owner.IsValid() || !mutants[i].Child.IsValid() ) RetireMutant( i );
	}

	void RetireMutant( int i )
	{
		var (_, child, cursor) = mutants[i];
		mutants.RemoveAt( i );
		if ( child.IsValid() )
		{
			ReleaseIdentity( child );
			child.GameObject.Destroy();
		}
		Enemies.Remove( child );
		actors.Remove( cursor );
		Simulation.Retire( cursor );
	}
}
