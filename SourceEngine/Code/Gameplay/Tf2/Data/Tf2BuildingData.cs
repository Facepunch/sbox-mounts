// Adapted from TF: Source 2's data/buildings/*.building (https://github.com/FractureENT/TF-Source-3).
// Copyright (c) 2022 Amper Software. MIT License: see LICENSE-TFS2.txt in this folder.

using System;

namespace Source1.Tf2;

/// <summary>
/// Stats for one Engineer building: what it costs, and its health and timing per level. Each building reads its own
/// asset from <c>data/tf2/buildings</c> and falls back to the built-in values below when the asset is missing, so
/// tuning a .tfbuild file in the editor changes the game without touching code. Models stay in code: they come from
/// the tf2 mount and differ in shape per building.
/// </summary>
[AssetType( Name = "TF2 Building", Extension = "tfbuild", Category = "Team Fortress 2" )]
public sealed class Tf2BuildingData : GameResource
{
	public sealed class LevelData
	{
		[Property] public float Health { get; set; } = 150;
		/// <summary>Seconds to construct (level 1) or to play the upgrade into this level.</summary>
		[Property] public float BuildSeconds { get; set; } = 1.5f;
		/// <summary>Metal the wrench must put in to reach the next level. Ignored on the last level.</summary>
		[Property] public int UpgradeCost { get; set; } = 200;
	}

	[Property] public string Title { get; set; }
	/// <summary>Metal the Construction PDA takes to place it.</summary>
	[Property] public int Cost { get; set; } = 100;
	[Property] public List<LevelData> Levels { get; set; } = [];
	/// <summary>Collision bounds, in TF2 units, around the building's origin on the ground.</summary>
	[Property] public Vector3 Mins { get; set; }
	[Property] public Vector3 Maxs { get; set; }

	public int MaxLevel => Math.Max( 1, Levels.Count );
	public LevelData Level( int level ) => Levels.Count == 0 ? new() : Levels[Math.Clamp( level, 1, Levels.Count ) - 1];
	public float MaxHealth( int level ) => Level( level ).Health;
	public BBox Bounds => new( Mins, Maxs );

	public static Tf2BuildingData Sentry => Get( "sentry", ref _sentry );
	public static Tf2BuildingData Dispenser => Get( "dispenser", ref _dispenser );
	public static Tf2BuildingData TeleporterEntrance => Get( "teleporter_entrance", ref _entrance );
	public static Tf2BuildingData TeleporterExit => Get( "teleporter_exit", ref _exit );

	static Tf2BuildingData _sentry, _dispenser, _entrance, _exit;

	static Tf2BuildingData Get( string name, ref Tf2BuildingData cache )
	{
		// Look the asset up again until it is found, so one that compiles after startup still takes effect.
		if ( cache is not null && cache.ResourcePath is not null ) return cache;
		var asset = ResourceLibrary.Get<Tf2BuildingData>( $"data/tf2/buildings/{name}.tfbuild" );
		if ( asset is not null && asset.Levels.Count > 0 ) return cache = asset;
		return cache ??= Fallback( name );
	}

	// TF2's own numbers. TF: Source 2 had the same health and build times but charged 100 metal for every building and
	// took 1.6 s per upgrade; these use live TF2's 130/100/50 metal and the upgrade time already tuned on the models here.
	static Tf2BuildingData Fallback( string name ) => name switch
	{
		"sentry" => Make( "Sentry Gun", 130, 10.5f, new( -20, -20, 0 ), new( 20, 20, 66 ) ),
		"dispenser" => Make( "Dispenser", 100, 21f, new( -24, -24, 0 ), new( 24, 24, 56 ) ),
		"teleporter_entrance" => Make( "Teleporter Entrance", 50, 21f, new( -24, -24, 0 ), new( 24, 24, 12 ) ),
		"teleporter_exit" => Make( "Teleporter Exit", 50, 21f, new( -24, -24, 0 ), new( 24, 24, 12 ) ),
		_ => throw new ArgumentException( $"Unknown building {name}" )
	};

	static Tf2BuildingData Make( string title, int cost, float buildSeconds, Vector3 mins, Vector3 maxs ) => new()
	{
		Title = title,
		Cost = cost,
		Mins = mins,
		Maxs = maxs,
		Levels =
		[
			new() { Health = 150, BuildSeconds = buildSeconds, UpgradeCost = 200 },
			new() { Health = 180, BuildSeconds = 1.5f, UpgradeCost = 200 },
			new() { Health = 216, BuildSeconds = 1.5f, UpgradeCost = 0 },
		]
	};
}
