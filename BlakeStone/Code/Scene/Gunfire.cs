using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;

namespace BlakeStone;

public sealed class BlakeGunfireListener : Component, BaseCombatWeapon.IEvents
{
	internal BlakeWorld World;
	protected override void OnDisabled()
	{
		// Despawn and replacement can happen before the next registry count.
		if ( World.IsValid() ) World.InvalidateShooters();
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( name != WeaponEvents.Attack || !Networking.IsHost || !World.IsValid() || !World.Active ||
			!weapon.IsValid() || weapon is BlakeGun ||
			!weapon.AttackDamageTags.Contains( "bullet" ) ) return;
		if ( weapon.Holder is BaseNpc npc )
		{
			if ( !npc.IsValid() || npc.GameObject != GameObject || npc.Health <= 0 ) return;
		}
		else if ( !weapon.IsHeld || weapon.Owner?.GameObject != GameObject || !GameObject.GetComponent<PlayerController>().IsValid() ) return;
		World.MakeNoise( WorldPosition );
	}

	internal static BlakeGunfireListener Attach( GameObject owner, BlakeWorld world )
	{
		var listener = owner.GetComponent<BlakeGunfireListener>() ?? owner.AddComponent<BlakeGunfireListener>();
		if ( listener.World == world ) return listener;
		listener.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.NotCloned;
		listener.World = world;
		return listener;
	}
}

public sealed partial class BlakeWorld
{
	// Wolf actors don't carry an inventory weapon. Resolve the scene on the
	// shot rather than retaining a cross-mount callback through map reload.
	public static void HearActorShot( GameObject source )
	{
		if ( !Networking.IsHost || !source.IsValid() ) return;
		foreach ( var world in source.Scene.GetAllComponents<BlakeWorld>() )
			if ( world.Active ) world.MakeNoise( source.WorldPosition );
	}

	IDisposable beforeUpdate, beforeFixed;
	int listenerCount = -1;

	// PostEntityFireBullets in Lua is independent of GetThirdPartyTargets.
	// Sandbox posts only to the holder. Bind before AI can fire, even while
	// the one-second targeting snapshot is still empty.
	void StartHearing()
	{
		beforeUpdate = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -100, BindShooters, nameof( BlakeWorld ), nameof( BindShooters ) );
		beforeFixed = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, -100, BindShooters, nameof( BlakeWorld ), nameof( BindShooters ) );
		BindShooters();
	}

	internal void InvalidateShooters() => listenerCount = -1;

	void BindShooters()
	{
		if ( !Active || !Networking.IsHost ) return;
		var npcs = Scene.GetSystem<NpcSystem>().Npcs;
		if ( npcs.Count == listenerCount ) return;
		listenerCount = npcs.Count;
		foreach ( var npc in npcs )
			if ( npc.IsValid() && npc is not BlakeNpcTarget )
				BlakeGunfireListener.Attach( npc.GameObject, this );
	}

	void StopHearing()
	{
		beforeUpdate?.Dispose();
		beforeFixed?.Dispose();
		if ( !Networking.IsHost || !Scene.IsValid() ) return;
		var listeners = new List<BlakeGunfireListener>();
		Scene.GetAll( listeners );
		foreach ( var listener in listeners )
			if ( listener.World == this ) listener.Destroy();
	}
}
