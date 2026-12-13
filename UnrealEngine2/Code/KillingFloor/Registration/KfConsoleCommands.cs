using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnrealEngine2.KillingFloor.Registration;

/// <summary>
/// Console shortcuts for trying Killing Floor content in a game such as Sandbox. They hand each prefab to the game's
/// own <c>spawn mountprefab:&lt;path&gt;</c> command, so the game's rules apply: weapons go straight into the player's
/// inventory and NPCs appear where the player is looking. A game without a <c>spawn</c> command ignores them.
/// </summary>
internal static class KfConsoleCommands
{
	const string Ident = "killingfloor";

	/// <summary>Every Killing Floor prefab with this loader tag ("weapon" or "npc"), as mount paths.</summary>
	static List<string> Prefabs( string tag )
	{
		if ( Directory.Get( Ident ) is not { IsMounted: true } mount )
		{
			Log.Warning( "Killing Floor isn't mounted: it must be installed through Steam." );
			return [];
		}
		return mount.GetAll( ResourceType.PrefabFile ).Where( x => x.Tags.Contains( tag ) ).Select( x => x.Path ).OrderBy( x => x ).ToList();
	}

	static string Name( string path ) => System.IO.Path.GetFileNameWithoutExtension( path );

	static bool Matches( string path, string filter ) =>
		string.IsNullOrWhiteSpace( filter ) || path.Contains( filter.Trim(), StringComparison.OrdinalIgnoreCase );

	static void Spawn( string path ) => ConsoleSystem.Run( "spawn", $"mountprefab:{path}" );

	static List<string> Weapons( string filter ) => Prefabs( "weapon" ).Where( x => Matches( Name( x ), filter ) ).ToList();

	/// <summary>
	/// <c>killingfloor_give_all [filter]</c>: every KF weapon, or those whose class contains the filter (e.g. "gold"),
	/// with the reserve of each of their ammo types filled to its KF carry limit.
	/// </summary>
	[ConCmd( "killingfloor_give_all", Help = "Give every Killing Floor weapon and fill its ammo, or only those whose name contains the filter (e.g. killingfloor_give_all gold)" )]
	public static void GiveAll( string filter = "" )
	{
		var weapons = Weapons( filter );
		// Ammo first: it doesn't depend on the weapons (the pool is per ammo type), and a weapon's starting ammo can't
		// push a full reserve past its cap.
		FillAmmo( filter ?? "" );
		foreach ( var path in weapons ) Spawn( path );
		Log.Info( $"Killing Floor: giving {weapons.Count} weapon(s) and full ammo." );
	}

	/// <summary>
	/// Fills the caller's reserve of every ammo type used by the weapons matching the filter, on the host (the
	/// inventory's ammo pool only replicates from there), as the game's own <c>spawn</c> command does.
	/// </summary>
	[Rpc.Broadcast]
	static void FillAmmo( string filter )
	{
		if ( !Networking.IsHost ) return;
		var caller = Rpc.Caller ?? Connection.Local;
		var player = Game.ActiveScene?.GetAllComponents<PlayerController>()
			.FirstOrDefault( p => (p.Network.Owner ?? Connection.Local) == caller );
		if ( player?.GameObject.GetComponentInChildren<BaseInventoryComponent>() is not { } inventory ) return;

		var types = new HashSet<BaseAmmoResource>();
		foreach ( var path in Weapons( filter ) )
		{
			var url = path.Contains( "://" ) ? path : $"mount://{Ident}/{path}";
			if ( GameObject.GetPrefab( url )?.GetComponentInChildren<BaseCombatWeapon>( true ) is not { } weapon ) continue;
			if ( weapon.PrimaryAmmoType is { } primary ) types.Add( primary );
			if ( weapon.SecondaryAmmoType is { } secondary ) types.Add( secondary );
		}
		foreach ( var type in types ) inventory.SetAmmo( type, type.MaxReserve );
	}

	/// <summary><c>killingfloor_give &lt;name&gt;</c>: the first KF weapon whose class contains the name, e.g. <c>killingfloor_give ak47</c>.</summary>
	[ConCmd( "killingfloor_give", Help = "Give one Killing Floor weapon by (part of) its class name, e.g. killingfloor_give syringe" )]
	public static void Give( string name )
	{
		var weapons = Prefabs( "weapon" );
		var match = weapons.FirstOrDefault( x => Name( x ).Equals( name, StringComparison.OrdinalIgnoreCase ) )
			?? weapons.FirstOrDefault( x => Matches( Name( x ), name ) );
		if ( match is null ) { Log.Warning( $"No Killing Floor weapon matches '{name}'. Try killingfloor_list weapons." ); return; }
		Spawn( match );
	}

	/// <summary>
	/// <c>killingfloor_spawn_npc &lt;name&gt; [count] [edition]</c>: a Zed by type (clot, crawler, fleshpound, boss...) in the
	/// standard, circus, halloween or christmas edition.
	/// </summary>
	[ConCmd( "killingfloor_spawn_npc", Help = "Spawn Killing Floor NPCs where you look: killingfloor_spawn_npc <zed type> [count] [standard|circus|halloween|christmas]" )]
	public static void SpawnNpc( string name, int count = 1, string edition = "standard" )
	{
		var npcs = Prefabs( "npc" );
		count = Math.Clamp( count, 1, 32 );
		for ( int i = 0; i < count; i++ )
		{
			var path = npcs.FirstOrDefault( x => x.Contains( $"/zeds/{edition}/", StringComparison.OrdinalIgnoreCase ) && Matches( Name( x ), name ) )
				?? npcs.FirstOrDefault( x => Matches( Name( x ), name ) );
			if ( path is null ) { Log.Warning( $"No Killing Floor NPC matches '{name}'. Try killingfloor_list npcs." ); return; }
			Spawn( path );
		}
	}

	/// <summary><c>killingfloor_list [weapons|npcs|hands]</c>: print the names the other commands and convars accept.</summary>
	[ConCmd( "killingfloor_list", Help = "List Killing Floor weapons, NPCs, or arms models for killingfloor_viewmodel_hands: killingfloor_list weapons | npcs | hands" )]
	public static void List( string what = "weapons" )
	{
		if ( what.StartsWith( "h", StringComparison.OrdinalIgnoreCase ) )
		{
			var hands = Components.KfViewModelHands.FindArmsModels();
			Log.Info( $"Arms models for {Components.KfViewModelHands.HandsVariable} ({hands.Count}):" );
			foreach ( var model in hands ) Log.Info( $"  {model}" );
			return;
		}

		var tag = what.StartsWith( "n", StringComparison.OrdinalIgnoreCase ) ? "npc" : "weapon";
		var paths = Prefabs( tag );
		var names = tag == "npc"
			? paths.Select( x => x[(x.IndexOf( "/npcs/", StringComparison.Ordinal ) + 6)..^".prefab".Length] )
			: paths.Select( Name );
		Log.Info( $"Killing Floor {(tag == "npc" ? "NPCs" : "weapons")} ({paths.Count}): {string.Join( ", ", names )}" );
	}
}
