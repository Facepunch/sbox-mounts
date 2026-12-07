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

	/// <summary><c>kf_give_all [filter]</c>: every KF weapon, or those whose class contains the filter (e.g. "gold").</summary>
	[ConCmd( "kf_give_all", Help = "Give every Killing Floor weapon, or those whose name contains the filter (e.g. kf_give_all gold)" )]
	public static void GiveAll( string filter = "" )
	{
		var weapons = Prefabs( "weapon" ).Where( x => Matches( Name( x ), filter ) ).ToList();
		foreach ( var path in weapons ) Spawn( path );
		Log.Info( $"Killing Floor: giving {weapons.Count} weapon(s)." );
	}

	/// <summary><c>kf_give &lt;name&gt;</c>: the first KF weapon whose class contains the name, e.g. <c>kf_give ak47</c>.</summary>
	[ConCmd( "kf_give", Help = "Give one Killing Floor weapon by (part of) its class name, e.g. kf_give syringe" )]
	public static void Give( string name )
	{
		var weapons = Prefabs( "weapon" );
		var match = weapons.FirstOrDefault( x => Name( x ).Equals( name, StringComparison.OrdinalIgnoreCase ) )
			?? weapons.FirstOrDefault( x => Matches( Name( x ), name ) );
		if ( match is null ) { Log.Warning( $"No Killing Floor weapon matches '{name}'. Try kf_list weapons." ); return; }
		Spawn( match );
	}

	/// <summary>
	/// <c>kf_spawn_npc &lt;name&gt; [count] [edition]</c>: a Zed by type (clot, crawler, fleshpound, boss...) in the
	/// standard, circus, halloween or christmas edition, a survivor by name, or <c>survivor</c> for a random one.
	/// </summary>
	[ConCmd( "kf_spawn_npc", Help = "Spawn Killing Floor NPCs where you look: kf_spawn_npc <zed type|survivor name|survivor> [count] [standard|circus|halloween|christmas]" )]
	public static void SpawnNpc( string name, int count = 1, string edition = "standard" )
	{
		var npcs = Prefabs( "npc" );
		count = Math.Clamp( count, 1, 32 );
		var survivors = npcs.Where( x => x.Contains( "/survivors/" ) ).ToList();
		for ( int i = 0; i < count; i++ )
		{
			string path;
			if ( name.Equals( "survivor", StringComparison.OrdinalIgnoreCase ) )
				path = survivors.Count > 0 ? survivors[Game.Random.Int( 0, survivors.Count - 1 )] : null;
			else
				path = npcs.FirstOrDefault( x => x.Contains( $"/zeds/{edition}/", StringComparison.OrdinalIgnoreCase ) && Matches( Name( x ), name ) )
					?? npcs.FirstOrDefault( x => Matches( Name( x ), name ) );
			if ( path is null ) { Log.Warning( $"No Killing Floor NPC matches '{name}'. Try kf_list npcs." ); return; }
			Spawn( path );
		}
	}

	/// <summary>
	/// <c>kf_muzzle [x y z [left] | off]</c>: check or nudge where the held KF weapon's shots leave from (see
	/// Weapons/MuzzlePlacement.cs; the muzzle tuning scene is the easier way to place them). With numbers it moves the
	/// muzzle of the model being shown (first or third person; the left gun's with <c>left</c>) to that position in its
	/// bone's own axes, shows markers, and prints the line to paste into the table. With nothing it shows the markers and
	/// prints the current position; <c>off</c> hides the markers.
	/// </summary>
	[ConCmd( "kf_muzzle", Help = "Show or move the held Killing Floor weapon's muzzle: kf_muzzle | kf_muzzle <x> <y> <z> [left] (in the muzzle bone's axes) | kf_muzzle off" )]
	public static void Muzzle( string x = "", string y = "0", string z = "0", string side = "" )
	{
		if ( x.Equals( "off", StringComparison.OrdinalIgnoreCase ) ) { Components.KfMuzzle.ShowMarkers = false; return; }
		var weapon = Game.ActiveScene?.GetAllComponents<Components.KfWeapon>().FirstOrDefault( w => w.IsHeld && !w.IsProxy && w.WeaponModel is not null );
		var model = weapon?.WeaponModel as Components.KfWeaponModel;
		bool left = side.StartsWith( "l", StringComparison.OrdinalIgnoreCase ) && model?.LeftMuzzle is not null;
		var muzzle = (left ? model?.LeftMuzzle : model?.RightMuzzle)?.GetComponent<Components.KfMuzzle>();
		if ( muzzle is null ) { Log.Warning( "Hold a Killing Floor weapon first." ); return; }
		Components.KfMuzzle.ShowMarkers = true;
		if ( x.Length > 0 )
		{
			if ( !float.TryParse( x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fx )
				|| !float.TryParse( y, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fy )
				|| !float.TryParse( z, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fz ) )
			{ Log.Warning( "kf_muzzle takes three numbers: a position in the muzzle bone's axes." ); return; }
			muzzle.Offset = new Vector3( fx, fy, fz );
			muzzle.Place();
		}
		var o = muzzle.Offset;
		string F( float v ) => v.ToString( "0.##", System.Globalization.CultureInfo.InvariantCulture );
		string table = muzzle.ThirdPerson ? "World" : muzzle.Left ? "ViewLeft" : "View";
		Log.Info( $"{muzzle.WeaponClass} (paste into {table} in Weapons/MuzzlePlacement.cs):" );
		Log.Info( $"		[\"{muzzle.WeaponClass}\"] = new( {F( o.x )}f, {F( o.y )}f, {F( o.z )}f )," );
	}

	/// <summary><c>kf_list [weapons|npcs]</c>: print the names the other commands accept.</summary>
	[ConCmd( "kf_list", Help = "List Killing Floor weapons or NPCs: kf_list weapons | kf_list npcs" )]
	public static void List( string what = "weapons" )
	{
		var tag = what.StartsWith( "n", StringComparison.OrdinalIgnoreCase ) ? "npc" : "weapon";
		var paths = Prefabs( tag );
		var names = tag == "npc"
			? paths.Select( x => x[(x.IndexOf( "/npcs/", StringComparison.Ordinal ) + 6)..^".prefab".Length] )
			: paths.Select( Name );
		Log.Info( $"Killing Floor {(tag == "npc" ? "NPCs" : "weapons")} ({paths.Count}): {string.Join( ", ", names )}" );
	}
}
