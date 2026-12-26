using System;

namespace EvolutionEngine;

/// <param name="NameTag">The tag of its name in the game's texts.</param>
/// <param name="Build">Adds the model and behaviour to the prefab.</param>
internal sealed record VehicleDefinition( string Name, string NameTag, string FallbackTitle, Action<VehicleBuilder> Build )
{
	/// <summary>Goes before the name, unless that has it already.</summary>
	public string Kind { get; init; }
	/// <summary>The body and animations of a vehicle that walks.</summary>
	public NpcDefinition Character { get; init; }
	/// <summary>The entry in Packages.bin that lists its sounds.</summary>
	public string Sounds { get; init; }
	/// <summary>The entry in Packages.bin that lists its effects.</summary>
	public string Effects { get; init; }
	/// <summary>The models of one that doesn't.</summary>
	public string[] Models { get; init; } = [];
}

/// <summary>Adds the vehicles to the mount.</summary>
internal static class WarframeVehicles
{
	const string Mechs = "/Lotus/Types/Enemies/Orokin/Entrati/EntratiTech/";
	const string MechSuits = "/Lotus/Powersuits/EntratiMech/";
	const string MechClips = "Orokin/NechroTech/";
	const string JetPacks = "/Lotus/Characters/Tenno/JetPacks/";
	const string ArchwingSuits = "/Lotus/Powersuits/Archwing/";
	const string VehicleSounds = "/Lotus/Sounds/Vehicles/";
	const string Boards = "/Lotus/Characters/Guild/Jetboard/KDriveModular/";
	const string Hoverboard = "/Lotus/Types/Enemies/Corpus/Venus/Hoverboard/";
	const string BoardStats = Hoverboard + "CrpHoverboardFlightAttribs";

	/// <summary>The game's version for players of the gun that the mechs hold.</summary>
	public const string MechGun = "/Lotus/Weapons/Tenno/Archwing/Primary/ThanoTechArchLongGun/ThanoTechLongGun";

	/// <summary>The game gives mechs thousands of health, to survive enemies that do far more damage than those here.</summary>
	const float MechHealthScale = 0.2f;

	static VehicleDefinition[] All =>
	[
		Mech( "necramech_voidrig", "/Lotus/Language/Necromech/MechNecroTechName", "Voidrig", "NechroTech/NechroTech", ["/Lotus/Characters/NewWar/ThanoMech/ThanoMechDeco"], VehicleSounds + "NechroMech/NechroMechStartSeq" ),
		Mech( "necramech_bonewidow", "/Lotus/Language/Necromech/ThanoTechMechName", "Bonewidow", "Thanotech/ThanoTech", [], VehicleSounds + "ThanoMech/ThanoMechStartSeq", "Orokin/NechroTech/Thano/" ),
		Wings( "archwing_odonata", "/Lotus/Language/Items/StandardArchwingName", "Odonata", "HarrierSystem/Harrier_skel.fbx", "StandardJetPack/StandardJetPack", "StandardJetPack/SkyStandardFlightJetPack" ),
		Wings( "archwing_odonata_prime", "/Lotus/Language/Items/OdonataPrimeName", "Odonata Prime", "HarrierSystem/PrimeArchwing_skel.fbx", "PrimeJetPack/PrimeJetPack", "PrimeJetPack/SkyPrimeFlightJetPack" ),
		new( "kdrive", "/Lotus/Language/SolarisVenus/KDriveItem", "K-Drive", BuildBoard )
		{
			Sounds = Hoverboard + "CrpHoverboardFlightJetPack",
			Effects = Hoverboard + "CrpHoverboardUnmannedAvatar",
			Models = [Boards + "Boards/CrpBoardA/CrpBoardA_skel.fbx", Boards + "Engines/CrpEnginesA/CrpEnginesA_skel.fbx", Boards + "Fronts/CrpFrontsA/CrpFrontsA_skel.fbx", Boards + "Jets/CrpJetsA/CrpJetsA_skel.fbx"]
		}
	];

	public static void Register( MountContext context, WarframeMount mount )
	{
		foreach ( var definition in All )
		{
			if ( !definition.Models.All( mount.ModelHeaders.Contains ) || definition.Character?.Clips().All( x => mount.ModelHeaders.Contains( x.Path ) ) == false )
			{
				Log.Warning( $"Skipping {definition.Name}, because this version of the game lacks some of its files" );
				continue;
			}
			NpcModelLoader model = null;
			if ( definition.Character is not null )
			{
				model = new NpcModelLoader( definition.Character ) { Flags = ResourceFlags.DeveloperOnly };
				context.Add( ResourceType.Model, $"models/vehicles/{definition.Name}", model );
			}
			var prefab = new VehiclePrefabLoader( definition, model );
			// The Sandbox game lists prefabs with this tag in its spawn menu.
			prefab.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/vehicles/{definition.Name}.prefab", prefab );
		}
	}

	/// <summary>The animations of the vehicle with these sounds, by the name they get in the model.</summary>
	public static IEnumerable<(string Name, string Path, bool Loops)> ClipsOf( string sounds ) => All.FirstOrDefault( x => x.Sounds == sounds )?.Character?.Clips() ?? [];

	public static string ModelPath( WarframeMount mount, VehicleDefinition definition ) => $"mount://{mount.Ident}/models/vehicles/{definition.Name}.vmdl";

	static VehicleDefinition Mech( string name, string nameTag, string title, string type, string[] parts, string walkSounds, string clips = MechClips ) => new( name, nameTag, title, builder =>
	{
		var info = builder.Info;
		var gun = new WeaponStats( builder.Mount.PackagesBin, MechGun );
		float height = info.Height;
		var mech = builder.Add<Necramech>( new( height * 0.2f, WarframeVehicle.StepHeight, height, height, new( height * 0.28f, height * 0.28f, height * 0.4f ) ), (info.Blueprint.Health ?? 5000) * MechHealthScale, 1500, Vector3.Up * height * 0.45f, new Vector3( height * 0.22f, 0, info.EyeHeight ) );
		mech.Renderer = builder.AddRenderer( mech.Visuals, builder.Models[0] );
		mech.AllowWeapons = false;
		mech.WalkSounds = walkSounds;
		mech.WalkSpeed = info.Speeds["walk"];
		mech.RunSpeed = info.Speeds["run"];
		mech.SprintSpeed = info.Speeds["sprint"];
		mech.Damage = gun.Damage;
		mech.FireDelay = gun.FireDelay;
		mech.Range = gun.Range * ModelLoader.InchesPerMeter;
		mech.PunchDurations = [info.Durations["attack0"], info.Durations["attack1"]];
	} )
	{
		Kind = "Necramech",
		Sounds = Mechs + type + "AnimTreeController",
		// The suits are named after the last part of the enemies.
		Effects = MechSuits + type[(type.IndexOf( '/' ) + 1)..],
		Character = new( name, title, NpcSide.Corpus, Mechs + type + "Agent" )
		{
			Avatar = Mechs + type + "Avatar",
			MoreParts = parts,
			HasNewWeapon = true,
			Idle = clips + "Idle",
			Combat = clips + "AimIdle",
			Walk = clips + "AimWalkForward",
			Run = clips + "JogForward",
			Attacks = [MechClips + "MeleeAttackA", MechClips + "MeleeAttackB"],
			MoreClips =
			[
				("back", clips + "AimWalkBackward", true), ("left", clips + "AimWalkLeft", true), ("right", clips + "AimWalkRight", true), ("sprint", clips + "Sprint", true),
				("jump", clips + "JumpB", false), ("fall", clips + "JumpLoopB", true), ("boost", clips + (clips == MechClips ? "JumpBoostLoop" : "JumpBoostLoopB"), true), ("land", clips + "JumpEnd", false),
				("slide", clips + (clips == MechClips ? "RocketSlideForwardB" : "RocketSlideForward"), true)
			]
		}
	};

	static VehicleDefinition Wings( string name, string nameTag, string title, string model, string stats, string sounds ) => new( name, nameTag, title, builder =>
	{
		float health = new EntityStats( builder.Mount.PackagesBin, ArchwingSuits + stats ).Number( "MaxHealthOverride" );
		var wings = builder.Add<Archwing>( new( 15, 1, 34, 76, new( 28, 36, 54 ) ), health, 80, Vector3.Up * 4, new Vector3( 8, 0, 68 ) );
		var bounds = builder.Models[0].Bounds;
		var renderer = builder.AddRenderer( wings.Visuals, builder.Models[0], Vector3.Up * (2 - bounds.Mins.z) );
		wings.Wings = renderer.GameObject;
		// They are made for the skeleton of a Warframe, which has this bone where a player's upper back is.
		wings.BackOffset = -(builder.Models[0].Bones.GetBone( "GAME_C1_SPINE3" )?.LocalTransform.Position ?? Vector3.Up * 47);
	} )
	{ Kind = "Archwing", Models = [JetPacks + model], Sounds = ArchwingSuits + sounds, Effects = ArchwingSuits + stats };

	static void BuildBoard( VehicleBuilder builder )
	{
		var stats = new EntityStats( builder.Mount.PackagesBin, BoardStats );
		var board = builder.Add<KDrive>( new( 14, 12, 42, 88, new( 74, 20, 16 ) ), 300, 80, Vector3.Up * 14, new Vector3( 4, 0, 80 ) );
		board.Seat = board.SeatPosition;
		board.Board = new GameObject( board.Visuals, true, "board" );
		var deck = builder.Models[0];
		Vector3[] places = [Vector3.Zero, PlaceOf( deck, "GAME_C1_ENGINE" ), PlaceOf( deck, "GAME_C1_FRONT" ), Vector3.Down * 6];
		for ( int i = 0; i < places.Length; i++ ) builder.AddRenderer( board.Board, builder.Models[i], places[i] + Vector3.Up * 13 );
		board.Speed = stats.Number( "MaxSpeed" ) * ModelLoader.InchesPerMeter;
		board.SprintSpeed = board.Speed * stats.Number( "JogSpeedFraction" );
		board.JumpSpeed = MathF.Sqrt( 2 * 800 * stats.Number( "JumpHeight" ) * ModelLoader.InchesPerMeter );

		static Vector3 PlaceOf( Model model, string bone ) => model.Bones.GetBone( bone )?.LocalTransform.Position ?? default;
	}
}
