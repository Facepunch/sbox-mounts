using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace BlakeStone;

// Host-only identity for Sandbox perception and death events. BlakeActor owns
// all combat state and never uses native NPC thinking, movement or ragdolls.
public sealed class BlakeNpcTarget : BaseNpc
{
	internal BlakeActor Actor;
	internal AnimationLayer Added;
	protected override void Think() { }
	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		hit.Cancelled = true;
		if ( Actor.IsValid() ) Actor.Hit( hit.DamageInfo );
	}
}

public sealed partial class BlakeWorld
{
	internal readonly List<BaseNpc> Foreign = [];
	float nextScan;

	internal static bool Eligible( BaseNpc npc ) => npc.IsValid() && npc is not BlakeNpcTarget &&
		npc.Active && npc.Health > 0 && !npc.Tags.Has( "notarget" );

	void IDamageable.IEvents.OnDying( IDamageable.DyingEvent e )
	{
		if ( !Networking.IsHost || e.Cancelled || !e.Instigator.IsValid() || !e.Victim.IsValid() ||
			!e.Victim.GetComponent<PlayerController>().IsValid() ) return;
		if ( e.Instigator.GetComponent<BlakeActor>() is { } actor && actor.World == this ) actor.Identify();
	}

	void ScanNpcs()
	{
		if ( Time.Now < nextScan ) return;
		nextScan = Time.Now + 1;
		foreach ( var old in Foreign )
			if ( old.IsValid() && !Eligible( old ) )
				foreach ( var actor in Actors )
					if ( actor.IsValid() && actor.Identity.IsValid() ) old.ClearRelationship( actor.GameObject );
		Foreign.Clear();
		Scene.GetAll( Foreign );
		for ( int i = Foreign.Count - 1; i >= 0; i-- )
			if ( !Eligible( Foreign[i] ) ) Foreign.RemoveAt( i );
	}

	internal static Vector3 AimCenter( Component target ) => target is PlayerController p ?
		p.WorldPosition + Vector3.Up * p.BodyHeight / 2 : target.GameObject.GetBounds().Center;

	internal static bool HitTarget( SceneTraceResult trace, Component target ) =>
		!trace.StartedSolid && (!trace.Hit || trace.GameObject == target.GameObject ||
		(trace.GameObject.IsValid() && (target is PlayerController ?
			trace.GameObject.GetComponentInParent<PlayerController>() == target :
			trace.GameObject.GetComponentInParent<BaseNpc>() == target)));
}

public sealed partial class BlakeActor
{
	internal BlakeNpcTarget Identity;
	float nextHostility;
	Component retaliation;

	void ReleaseIdentity()
	{
		if ( !Identity.IsValid() ) return;
		if ( World.IsValid() )
			foreach ( var npc in World.Foreign )
				if ( npc.IsValid() ) npc.ClearRelationship( GameObject );
		var layer = Identity.Added;
		Identity.Actor = null;
		Identity.Destroy();
		if ( layer.IsValid() ) layer.Destroy();
		Identity = null;
	}

	internal void Identify()
	{
		if ( Identity.IsValid() ) return;
		var old = GetComponent<AnimationLayer>( true );
		var id = GameObject.AddComponent<BlakeNpcTarget>( false );
		id.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotCloned | ComponentFlags.NotNetworked;
		id.Actor = this;
		id.Faction = "bstone";
		id.DisplayName = Def.Title;
		id.EyeHeight = box.Scale.z / 2;
		id.MaxHealth = maximum;
		id.Health = Math.Max( 1, Health );
		Identity = id;
		id.Enabled = true;
		if ( !old.IsValid() )
		{
			id.Added = GetComponent<AnimationLayer>( true );
			if ( id.Added.IsValid() ) id.Added.Flags |= id.Flags;
		}
		nextHostility = 0;
	}

	void Relationships()
	{
		if ( !Shootable || Def.Prop || World.Foreign.Count == 0 )
		{
			ReleaseIdentity();
			return;
		}
		Identify();
		if ( Identity.Health != Math.Max( 1, Health ) ) Identity.Health = Math.Max( 1, Health );
		if ( Time.Now < nextHostility ) return;
		nextHostility = Time.Now + 3;
		foreach ( var npc in World.Foreign )
		{
			if ( !BlakeWorld.Eligible( npc ) ) continue;
			int priority = Math.Clamp( 80 - (int)(npc.WorldPosition.Distance( WorldPosition ) / 30), 1, 80 );
			npc.SetRelationship( GameObject, Disposition.Hostile, priority );
		}
	}

	void RememberDamage( GameObject source )
	{
		if ( !source.IsValid() || informant || Def.Prop ) return;
		Component target = source.GetComponentInParent<PlayerController>();
		target ??= source.GetComponentInParent<BaseNpc>();
		if ( !Alive( target ) || target is BlakeNpcTarget ) return;
		if ( World.Portable )
		{
			if ( target is PlayerController player && !SourcePlayer( player ) ) return;
			retaliation = target;
		}
		else if ( fighting ) return;
		path?.ClearTarget();
		memory = target.WorldPosition - World.WorldPosition;
	}

	GameObject KillSource( in DamageInfo hit )
	{
		var source = hit.Attacker;
		if ( source.IsValid() && source.GetComponentInParent<PlayerController>( true ).IsValid() ) return source;
		var find = Game.TypeLibrary.GetType( "DamageBlame" )?.GetStaticMethod( "Find" );
		if ( find?.Invoke( null, new object[] { hit, GameObject } ) is Component p && p.IsValid() ) return p.GameObject;
		return source;
	}

	void NotifyDeath( in DamageInfo hit, GameObject source )
	{
		try
		{
			Identify();
			// BaseNpc completes a lethal hit even after a nested cancellation.
			// The identity supplies the feed only. Blake owns the death sequence.
			var death = new IDamageable.DeathEvent { Victim = GameObject, DamageInfo = hit, Instigator = source };
			Scene.RunEvent<IDamageable.IEvents>( listener => listener.OnDied( death ) );
		}
		finally { ReleaseIdentity(); }
	}
}
