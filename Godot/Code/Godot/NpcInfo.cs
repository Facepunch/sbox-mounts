using System;

namespace CrueltySquad.Godot;

/// <summary>One of an enemy's AudioStreamPlayer3Ds: Godot's own settings for it. No MaxDistance (0) is heard however far.</summary>
public sealed record NpcSound( string Path, float Pitch, float UnitDb, float MaxDb, float UnitSize, float MaxDistance );

/// <summary>
/// An enemy or civilian scene (Entities/Enemies/E_*.tscn), read for what bringing it to life needs: EnemyHandler.gd's
/// health and flags on the root, the movement script's tuning on Body, the gun Body/Rotation_Helper/Weapon carries
/// (weapon.gd's current_weapon), its sounds, and its body capsule. Distances are in metres, Godot axes.
/// </summary>
public sealed class NpcInfo
{
	public string ScenePath { get; init; }
	public string Name { get; init; }

	// EnemyHandler.gd
	public float Health { get; init; } = 100;
	public float Armor { get; init; }
	public bool Civilian { get; init; }
	public bool Creature { get; init; }
	public float FleeHealth { get; init; } = 25;
	public float GibHealth { get; init; } = -50;

	/// <summary>cancer_immunity: the DNA scrambler does nothing to it.</summary>
	public bool CancerImmunity { get; init; }

	/// <summary>poison_death: bursts into toxic gas a second after dying.</summary>
	public bool PoisonDeath { get; init; }

	// E_Grunt_Movement_New.gd (and the other movement scripts, which share these names)
	public float MoveSpeed { get; init; } = 4.5f;
	public float EngageDistance { get; init; } = 7;
	public float ReactionTime { get; init; } = 9;
	public int BurstSize { get; init; } = 15;
	public bool Melee { get; init; }

	/// <summary>Ticks between looking up the way to the player, how near them (m) it thinks at all, and how much sooner a point on its way counts as reached.</summary>
	public int PathingFrequency { get; init; } = 100;
	public float AiDistance { get; init; } = 100;
	public float PathingSize { get; init; }
	public bool NoPatrol { get; init; }

	/// <summary>crusher: 100 damage to whatever it walks into. civ_killer: always attacking, and on the move.</summary>
	public bool Crusher { get; init; }
	public bool CivKiller { get; init; }

	/// <summary>Stupid_Civilian.gd's run_speed, immune_to_fall_damage and free; flesh_rat.gd's jumper.</summary>
	public float RunSpeed { get; init; } = 6;
	public bool FallProof { get; init; }
	public bool Free { get; init; }
	public bool Jumper { get; init; }
	public bool Rotate { get; init; } = true;

	/// <summary>weapon.gd's current_weapon on Body/Rotation_Helper/Weapon, or null for no gun.</summary>
	public int? Weapon { get; init; }

	/// <summary>weapon.gd's double_mg (the necromechs): each AMG4 round hits twice, the second a frame later.</summary>
	public bool DoubleMg { get; init; }

	/// <summary>The gun's fire sound as the body sets it (e.g. SMG_Sound), with its pitch and loudness.</summary>
	public string FireSound { get; init; }
	public float FirePitch { get; init; } = 1;
	public float FireUnitSize { get; init; } = 1;

	public string PainSound { get; init; }
	public float PainPitch { get; init; } = 1;

	/// <summary>
	/// flesh_rat.gd's SFX/Chatter (the zombies' gurgle): played over and over while it's alive and the player is within
	/// 20 m. Pitch, loudness cap (max_db) and unit size from the node.
	/// </summary>
	public string ChatterSound { get; init; }
	public float ChatterPitch { get; init; } = 1;
	public float ChatterMaxDb { get; init; } = 3;
	public float ChatterUnitSize { get; init; } = 1;

	/// <summary>The body's capsule (Body_CollisionShape).</summary>
	public float Radius { get; init; } = 0.3f;
	public float Height { get; init; } = 1.8f;

	/// <summary>Height of the head hitbox (Collisions/Head) above the feet.</summary>
	public float HeadHeight { get; init; } = 1.6f;

	/// <summary>Enemy_Melee_Weapon.gd: what a melee attacker's hit does, how far it reaches, and its sound.</summary>
	public float MeleeDamage { get; init; } = 75;
	public float MeleeRange { get; init; } = 1.5f;
	public string AttackSound { get; init; }

	/// <summary>Its steps are heard: only E_Grunt_Movement_New.gd has any. Civilians (Stupid_Civilian.gd) and flesh_rat.gd's rats and zombies go silently.</summary>
	public bool Footsteps { get; init; }

	/// <summary>FireSound is a plain AudioStreamPlayer: as loud however far off it is.</summary>
	public bool FireEverywhere { get; init; }

	/// <summary>Body/Movement_Sound (the creepers' and necromechs' servos), over and over while it walks.</summary>
	public NpcSound MovementSound { get; init; }

	/// <summary>Body/Chatter (the Chief's), playing by itself until it dies.</summary>
	public NpcSound AmbientSound { get; init; }

	/// <summary>A level's Body/Knocksound and its Voice (Randomsound.gd: the assassin waiting behind the door), until it sees the player.</summary>
	public NpcSound KnockSound { get; init; }
	public NpcSound KnockVoice { get; init; }
	public float AttackPitch { get; init; } = 1;

	public List<string> Animations { get; } = [];

	/// <summary>Whether it has a separate head (Head_Mesh), which a head shot can blow off.</summary>
	public bool HasHead { get; init; }

	/// <summary>
	/// The hitboxes bullets meet (Collisions/Head, Torso, Legs, which EnemyHandler.gd moves under Body): each box in the
	/// body's space, its half size (Godot axes), and how much of a hit gets through: Enemy_Torso.gd's damage_multiplier,
	/// 2 on the head, 0.5 on the legs, 1 elsewhere. Spheres and capsules are boxed round.
	/// </summary>
	public IReadOnlyList<(string Part, GdTransform Transform, GdVector3 Extents)> Hitboxes { get; init; } = [];

	/// <summary>Enemies among its GIBS (the fleshman's E_Fleshrat.tscn): they come out alive when it bursts.</summary>
	public IReadOnlyList<string> GibNpcs { get; init; } = [];

	/// <summary>Its Enemy_Melee_Weapon's toxic: a bite (the fleshrat's) poisons the player (set_toxic()).</summary>
	public bool ToxicBite { get; init; }

	/// <summary>
	/// Acid_Spray_Weapon.gd (the flower): each AI_shoot() lobs an Acid_Ball.tscn from Body/Rotation_Helper/Weapon instead of
	/// firing a gun, with no sound. <see cref="AcidForward"/> is how far ahead of the body that is.
	/// </summary>
	public bool AcidSpray { get; init; }
	public float AcidForward { get; init; }

	/// <summary>
	/// flesh_rat.gd (the zombies, the fleshrat): it walks right up to the player and stops to bite within this many metres
	/// (attack_distance), rather than at an engage distance.
	/// </summary>
	public float? AttackDistance { get; init; }

	/// <summary>flesh_rat.gd's anim_speed: how fast its Walk plays.</summary>
	public float WalkRate { get; init; } = 1;

	/// <summary>Stupid_Civilian.gd (and Dynamic_NPC.gd, which extends it): has something to say when used.</summary>
	public bool Talks { get; init; }

	/// <summary>
	/// What it says, in order (the script's LINES); empty for one of the level's. Dynamic_NPC.gd's people have DYN_LINES too,
	/// a set for how far the game's got, "N" where there's nothing new: the first real set comes before the LINES, which the
	/// game leaves them with.
	/// </summary>
	public IReadOnlyList<string> Lines { get; init; } = [];

	/// <summary>
	/// flesh_rat.gd's immortal (the zombies): dead, it lies there for 200 ticks, then plays Undie and gets up with 50 health
	/// again. It never comes apart.
	/// </summary>
	public bool Immortal { get; init; }

	/// <summary>Body/Muzzleflash (muzzleflash.tscn) in the scene's root space, shown for a moment on each shot; null if it has none.</summary>
	public GdTransform? MuzzleFlash { get; init; }

	/// <summary>
	/// The flashes inside Body/Muzzleflash where it's an empty node holding several (the necromechs' E_Killerbot and
	/// E_Godbot: one on each of their two guns), relative to Body like <see cref="MuzzleFlash"/>; empty otherwise.
	/// </summary>
	public IReadOnlyList<GdTransform> MuzzleFlashes { get; init; } = [];

	/// <summary>weapon.gd's audio list: the sound node each gun plays, by (shifted) weapon index.</summary>
	static readonly string[] SoundNodes =
	[
		"Pistol_Sound", "SMG_Sound", "Dart_Sound", "Dart_Sound", "Shotgun_Sound", "RL_Sound", "Sniper_Sound", "AR_Sound",
		"S_SMG_Sound", "Nambu_Sound", "RL_Sound", "MG3_Sound", "Shotgun_Sound", "Pistol_Sound", "Shotgun_Sound", "Nambu_Sound",
		"Rad_Sound", null, "Nambu_Sound", "AN94_Sound", "VAG72_Sound", "Steyr_Sound", "Pistol_Sound", "FT_Sound", "FT_Sound",
		"SKS_Sound", "Nailer_Sound", "Shotgun_Sound", "Light_Sound",
	];

	/// <summary>The one NPC written into a level: the talker in Apartment Atrocity.</summary>
	public static readonly string[] WrittenScenes = ["Levels/Level6.tscn/Civilian2.tscn"];

	public static bool IsNpcScene( string scenePath )
	{
		var path = GodotPath.Normalize( scenePath );
		var name = System.IO.Path.GetFileName( path );
		return path.StartsWith( "Entities/Enemies/", StringComparison.OrdinalIgnoreCase )
			&& (name.StartsWith( "E_", StringComparison.OrdinalIgnoreCase ) || name.StartsWith( "Obj_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "House_", StringComparison.OrdinalIgnoreCase )
				|| name.Equals( "Elsa.tscn", StringComparison.OrdinalIgnoreCase ) || name.Equals( "NPC_Dynamic_Muscle.tscn", StringComparison.OrdinalIgnoreCase ));
	}

	static float Num( object value, float fallback ) => value switch
	{
		long l => l,
		int i => i,
		double d => (float)d,
		float f => f,
		_ => fallback,
	};

	public static NpcInfo Read( GodotResources resources, string scenePath, IReadOnlyDictionary<string, object> overrides = null, SceneOverrides level = null )
	{
		var nodes = SceneFlattener.Flatten( resources, scenePath );
		if ( nodes.Count == 0 )
			return null;

		var world = new Dictionary<string, GdTransform>();
		foreach ( var node in nodes )
		{
			var parent = node.Parent is not null && world.TryGetValue( node.Parent, out var pw ) ? pw : GdMath.Identity;
			var local = node.Parent is not null && node["transform"] is GdTransform t ? t : GdMath.Identity;
			world[node.Path] = GdMath.Multiply( parent, local );
		}

		var root = nodes[0];
		object Root( string name ) => overrides is not null && overrides.TryGetValue( name, out var o ) ? o : root[name];

		var body = nodes.FirstOrDefault( n => n.Path == "Body" );
		object Body( string name ) => body?[name];

		// A sound under Body as the scene has it, with what the level changes about it (or adds).
		NpcSound SoundAt( string path )
		{
			var node = nodes.FirstOrDefault( n => n.Path == path );
			var changed = level?.Nodes.GetValueOrDefault( path );
			object Value( string name ) => changed?[name] ?? node?[name];
			return Value( "stream" ) is GdResourceRef { External: true } stream
				? new NpcSound( stream.Path, Num( Value( "pitch_scale" ), 1 ), Num( Value( "unit_db" ), 0 ), Num( Value( "max_db" ), 3 ), Num( Value( "unit_size" ), 1 ), Num( Value( "max_distance" ), 0 ) )
				: null;
		}

		// The gun logic node and its sound.
		var weapon = nodes.FirstOrDefault( n => n.Path.StartsWith( "Body/", StringComparison.Ordinal ) && n.Name == "Weapon" );
		// flesh_rat.gd (the zombies) has no melee flag: it always fights with its Enemy_Melee_Weapon.
		var rat = body?["script"] is GdResourceRef { External: true, Path: { } bodyScript } && bodyScript.EndsWith( "flesh_rat.gd", StringComparison.OrdinalIgnoreCase );
		var melee = Body( "melee" ) is true || rat;
		var acid = weapon?["script"] is GdResourceRef { External: true, Path: { } weaponScript } && weaponScript.EndsWith( "Acid_Spray_Weapon.gd", StringComparison.OrdinalIgnoreCase );
		var rotationHelper = nodes.FirstOrDefault( n => n.Path == "Body/Rotation_Helper" );

		// weapon.gd on an NPC moves every gun from W_BLACKJACK up one place (the list gained the blackjack later).
		int? weaponIndex = null;
		if ( weapon is not null && !melee )
		{
			var index = (int)Num( weapon["current_weapon"], 0 );
			weaponIndex = index >= 3 ? index + 1 : index;
		}

		var soundNode = weaponIndex is { } wi && wi < SoundNodes.Length ? SoundNodes[wi] : null;
		var fire = weapon is null ? null
			: nodes.FirstOrDefault( n => n.Parent == weapon.Path && n.Name == soundNode && n["stream"] is GdResourceRef { External: true } )
				?? nodes.FirstOrDefault( n => n.Parent == weapon.Path && n.Type is "AudioStreamPlayer3D" or "AudioStreamPlayer" && n["stream"] is GdResourceRef { External: true } );
		var attack = weapon is null ? null : nodes.FirstOrDefault( n => n.Parent == weapon.Path && n.Name == "Attack_Sound" );
		var meleeRay = weapon is null ? null : nodes.FirstOrDefault( n => n.Parent == weapon.Path && n.Type == "RayCast" );
		var meleeRange = meleeRay?["cast_to"] is GdVector3 castTo ? MathF.Sqrt( castTo.X * castTo.X + castTo.Y * castTo.Y + castTo.Z * castTo.Z ) : 1.5f;

		var pain = nodes.FirstOrDefault( n => n.Path == "Body/SFX/Pain1" );
		var chatter = nodes.FirstOrDefault( n => n.Path == "Body/SFX/Chatter" );
		var capsule = nodes.FirstOrDefault( n => n.Path.StartsWith( "Body/", StringComparison.Ordinal ) && n.Type == "CollisionShape" && n["disabled"] is not true );
		var radius = 0.3f;
		var height = 1.8f;
		if ( capsule?["shape"] is GdResourceRef shapeRef )
		{
			var context = capsule.ContextFor( "shape" );
			var (shape, _) = resources.Resolve( context.File, shapeRef );
			if ( shape?.Type == "CapsuleShape" )
			{
				radius = Num( shape["radius"], radius );
				// A Godot 3 capsule's height is its middle; the ends add a radius each.
				height = Num( shape["height"], 1 ) + radius * 2;
			}
		}


		// Collisions/Head, Torso and Legs, and the boxes on them.
		var hitboxes = new List<(string, GdTransform, GdVector3)>();
		foreach ( var part in nodes.Where( n => n.Parent == "Collisions" && n.Name is "Head" or "Torso" or "Legs" ) )
		{
			var kind = part["head"] is true ? "Head" : part.Name == "Legs" ? "Legs" : "Torso";
			foreach ( var shapeNode in nodes.Where( n => n.Parent == part.Path && n.Type == "CollisionShape" && n["disabled"] is not true ) )
			{
				if ( shapeNode["shape"] is not GdResourceRef boxRef || !world.TryGetValue( shapeNode.Path, out var at ) )
					continue;
				var shapeContext = shapeNode.ContextFor( "shape" );
				var (shape, _) = resources.Resolve( shapeContext.File, boxRef );
				GdVector3? extents = shape?.Type switch
				{
					"BoxShape" => shape["extents"] is GdVector3 e ? e : new GdVector3( 1, 1, 1 ),
					"SphereShape" => new GdVector3( Num( shape["radius"], 1 ), Num( shape["radius"], 1 ), Num( shape["radius"], 1 ) ),
					// Godot 3's capsule lies along Z; its height is the middle, the ends add a radius each.
					"CapsuleShape" => new GdVector3( Num( shape["radius"], 1 ), Num( shape["radius"], 1 ), Num( shape["height"], 1 ) / 2 + Num( shape["radius"], 1 ) ),
					"CylinderShape" => new GdVector3( Num( shape["radius"], 1 ), Num( shape["height"], 2 ) / 2, Num( shape["radius"], 1 ) ),
					_ => null,
				};
				if ( extents is { } ext )
					hitboxes.Add( (kind, at, ext) );
			}
		}

		var gibNpcs = Root( "GIBS" ) is List<object> gibList
			? gibList.OfType<GdResourceRef>().Where( r => r.External && r.Path is not null && r.Path.StartsWith( "Entities/Enemies/", StringComparison.OrdinalIgnoreCase ) )
				.Select( r => r.Path ).ToList()
			: [];

		object Said( string name ) => level?.Nodes.GetValueOrDefault( "Body" )?[name] ?? Body( name );
		var lines = new List<string>();
		if ( Said( "DYN_LINES" ) is List<object> sets )
			lines.AddRange( sets.OfType<List<object>>().Select( s => s.OfType<string>().ToList() ).FirstOrDefault( s => s.Count > 0 && s[0].Trim( '"' ) != "N" ) ?? [] );
		if ( Said( "LINES" ) is List<object> own )
			lines.AddRange( own.OfType<string>().Where( s => s.Length > 0 ) );
		var script = Body( "script" ) is GdResourceRef { External: true, Path: { } bodyPath } ? System.IO.Path.GetFileName( bodyPath ).ToLowerInvariant() : null;
		var civilianScript = script is "stupid_civilian.gd" or "dynamic_npc.gd";

		var info = new NpcInfo
		{
			Talks = civilianScript,
			Lines = lines,
			Hitboxes = hitboxes,
			GibNpcs = gibNpcs,
			ToxicBite = melee && weapon?["toxic"] is true,
			ScenePath = GodotPath.Normalize( scenePath ),
			Name = root.Name,
			Health = Num( Root( "health" ), 100 ),
			Armor = Num( Root( "armor" ), 0 ),
			Civilian = Root( "civilian" ) is true,
			Creature = Root( "creature" ) is true,
			FleeHealth = Num( Root( "flee_health" ), 25 ),
			GibHealth = Root( "gib" ) is false ? -1e9f : Num( Root( "gib_health" ), -50 ), // gib off (the fleshrat): it never bursts
			PoisonDeath = Root( "poison_death" ) is true,
			CancerImmunity = Root( "cancer_immunity" ) is true,
			// Each script's own default: E_Grunt_Movement_New.gd's 4.5, Stupid_Civilian.gd's and flesh_rat.gd's 2.
			MoveSpeed = Num( Body( "move_speed" ), rat || civilianScript ? 2 : 4.5f ),
			RunSpeed = Num( Body( "run_speed" ), 6 ),
			PathingFrequency = (int)Num( Body( "pathing_frequency" ), 100 ),
			AiDistance = Num( Body( "ai_distance" ), 100 ),
			PathingSize = Num( Body( "path_finding_size_modifier" ), 0 ),
			NoPatrol = Body( "no_patrol" ) is true,
			Crusher = Body( "crusher" ) is true,
			CivKiller = Body( "civ_killer" ) is true,
			FallProof = Body( "immune_to_fall_damage" ) is true,
			Free = Body( "free" ) is true,
			Jumper = rat && Body( "jumper" ) is not false,
			EngageDistance = Num( Body( "engage_distance" ), 7 ),
			ReactionTime = Num( Body( "reaction_time" ), 9 ),
			BurstSize = (int)Num( Body( "burst_size" ), 15 ),
			Melee = melee,
			AcidSpray = acid,
			AcidForward = acid && rotationHelper?["transform"] is GdTransform rh ? -rh.Origin.Z : 0,
			AttackDistance = rat ? Num( Body( "attack_distance" ), 1 ) : null,
			WalkRate = rat ? Num( Body( "anim_speed" ), 1 ) : 1,
			Immortal = rat && Body( "immortal" ) is true,
			MeleeDamage = melee ? Num( weapon?["damage"], 75 ) : 0,
			MeleeRange = meleeRange,
			AttackSound = attack?["stream"] is GdResourceRef { External: true } att ? att.Path : null,
			Footsteps = !rat && !civilianScript,
			FireEverywhere = fire?.Type == "AudioStreamPlayer",
			MovementSound = SoundAt( "Body/Movement_Sound" ),
			AmbientSound = nodes.Any( n => n.Path == "Body/Chatter" && n["autoplay"] is true ) ? SoundAt( "Body/Chatter" ) : null,
			KnockSound = SoundAt( "Body/Knocksound" ),
			KnockVoice = SoundAt( "Body/Knocksound/Voice" ),
			AttackPitch = Num( attack?["pitch_scale"], 1 ),
			Rotate = Body( "rotate" ) is not false,
			Weapon = Root( "civilian" ) is true ? null : weaponIndex,
			DoubleMg = weapon?["double_mg"] is true,
			FireSound = melee || acid ? null : fire?["stream"] is GdResourceRef { External: true } fs ? fs.Path : null,
			FirePitch = Num( fire?["pitch_scale"], 1 ),
			FireUnitSize = Num( fire?["unit_size"], 1 ),
			PainSound = pain?["stream"] is GdResourceRef { External: true } ps ? ps.Path : null,
			PainPitch = Num( pain?["pitch_scale"], 1 ),
			ChatterSound = chatter?["stream"] is GdResourceRef { External: true } cs ? cs.Path : null,
			ChatterPitch = Num( chatter?["pitch_scale"], 1 ),
			ChatterMaxDb = Num( chatter?["max_db"], 3 ),
			ChatterUnitSize = Num( chatter?["unit_size"], 1 ),
			Radius = radius,
			Height = height,
			// EnemyHandler.gd moves the skeleton under Body when it starts, keeping its local transform: so at run time the
			// flash sits where Body puts it relative to Body, in the same space as the skeleton is relative to the root.
			MuzzleFlash = nodes.FirstOrDefault( n => n.Path == "Body/Muzzleflash" ) is { } flash && world.TryGetValue( flash.Path, out var ft )
				? GdMath.Multiply( GdMath.Inverse( world["Body"] ), ft ) : null,
			MuzzleFlashes = nodes.Where( n => n.Path.StartsWith( "Body/Muzzleflash/", StringComparison.Ordinal ) && n.Path.Count( c => c == '/' ) == 2 )
				.Where( n => world.ContainsKey( n.Path ) )
				.Select( n => GdMath.Multiply( GdMath.Inverse( world["Body"] ), world[n.Path] ) ).ToList(),
			HasHead = nodes.Any( n => n.Name == "Head_Mesh" ),
			// The head hitbox follows the head bone at run time; its rest place is unreliable, so take the top of the capsule.
			HeadHeight = height - 0.3f,
		};

		foreach ( var player in nodes.Where( n => n.Type == "AnimationPlayer" ) )
		{
			foreach ( var key in player.Node.Properties.Keys.Where( k => k.StartsWith( "anims/", StringComparison.Ordinal ) ) )
				info.Animations.Add( key[6..] );
		}

		return info;
	}
}
