using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine2.KillingFloor.Script;

namespace UnrealEngine2.KillingFloor.Npcs;

/// <summary>The special behaviour a Zed type has on top of walking up to you and hitting you.</summary>
public enum ZedSpecial
{
	None,
	/// <summary>Clot: its claws grab a player and hold them in place until it dies.</summary>
	Grab,
	/// <summary>Crawler: leaps at its target.</summary>
	Leap,
	/// <summary>Stalker: nearly invisible until close or hurt.</summary>
	Cloak,
	/// <summary>Gorefast: charges (runs) at targets within 700 units.</summary>
	Charge,
	/// <summary>Bloat: vomits bile and bursts on death.</summary>
	Bile,
	/// <summary>Siren: screams, hurting everything nearby.</summary>
	Scream,
	/// <summary>Husk: shoots fireballs from range.</summary>
	Fireball,
	/// <summary>Scrake and Fleshpound: enrage when hurt and charge.</summary>
	Rage,
	/// <summary>Patriarch: chaingun, rockets, impale and self-heal.</summary>
	Patriarch,
}

/// <summary>The animation names an NPC graph is built from (KF sequence names; missing ones are skipped).</summary>
public sealed record NpcAnimations
{
	public string Idle { get; init; }
	public string Walk { get; init; }
	public string Run { get; init; }
	public float WalkSpeed { get; init; } = 60;
	public float RunSpeed { get; init; } = 160;
	public string[] Attacks { get; init; } = [];
	public string[] Hits { get; init; } = [];
	/// <summary>
	/// Survivors only: KF's per-weapon animation sets (the attachment's <c>IdleWeaponAnim</c> without "Idle_", such as
	/// <c>AK47</c> or <c>Katana</c>). The graph picks one by its <c>kf_weapon</c> parameter (see
	/// <see cref="Loaders.KfNpcGraph"/>); sets the model lacks are skipped.
	/// </summary>
	public string[] WeaponSets { get; init; } = [];
	/// <summary>Upper-body flinches by hit direction: front, back, left, right (KF's <c>KFHitFront/Back/Left/Right</c>).</summary>
	public string[] DirectionalHits { get; init; } = [];
	/// <summary>
	/// One-shot clips by trigger name, played on the upper body only (from KF's <c>FireRootBone</c>,
	/// <c>CHR_Spine1</c>) so the legs keep walking: <c>attack_move</c> and the Bloat's <c>bile_move</c>
	/// (see <see cref="NpcCatalog.MovingAttacks"/>).
	/// </summary>
	public Dictionary<string, string[]> MovingClips { get; init; } = new();
	/// <summary>One-shot clips by trigger name (for example <c>rage</c> → <c>PoundRage</c>).</summary>
	public Dictionary<string, string> Specials { get; init; } = new();
}

/// <summary>One Zed class (one seasonal edition of one Zed type), from KFChar's <c>Zombie*_STANDARD/_CIRCUS/_HALLOWEEN/_XMas</c>.</summary>
public sealed record ZedInfo
{
	public string ClassName { get; init; }
	public string Type { get; init; }
	public string Edition { get; init; }
	public string Title { get; init; }
	public string Mesh { get; init; }
	public (string Ref, string Type)[] Skins { get; init; } = [];
	public float Health { get; init; }
	/// <summary>Ground speed in Unreal units per second.</summary>
	public float Speed { get; init; }
	public float MeleeDamage { get; init; }
	public float MeleeRange { get; init; }
	/// <summary>How much larger KF draws the mesh than its raw size (DrawScale, 1.05 to 1.4).</summary>
	public float DrawScale { get; init; } = 1;
	/// <summary>Half its collision cylinder's height, in Unreal units: KF stands the pawn this far above the floor.</summary>
	public float CollisionHeight { get; init; } = 44;
	public float CollisionRadius { get; init; } = 26;
	/// <summary>KF's <c>PrePivot.Z</c>: how far the mesh is drawn above the pawn's centre, in Unreal units.</summary>
	public float PivotZ { get; init; }
	/// <summary>How many full-body stuns it can ever take (-1 is unlimited; Scrakes and Fleshpounds have one).</summary>
	public int StunsRemaining { get; init; } = -1;
	/// <summary>KF effect class drawn on the Zed while it burns (<c>BurnEffect</c>, normally KFMonsterFlame).</summary>
	public string BurnEffect { get; init; }
	/// <summary>Chance (0-1) that an attack is made on the move (see <see cref="NpcCatalog.MovingAttacks"/>).</summary>
	public float MovingAttackChance { get; init; }
	/// <summary>KF effect class played when it dies: the Bloat's <c>BileExplosion</c>.</summary>
	public string DeathEffect { get; init; }
	/// <summary>Seconds a stun stops it attacking.</summary>
	public float StunTime { get; init; } = 1;
	public ZedSpecial Special { get; init; }
	public NpcAnimations Animations { get; init; }
	public string MoanSound { get; init; }
	public string MeleeHitSound { get; init; }
	public string PainSound { get; init; }
	public string DeathSound { get; init; }
	public string ChallengeSound { get; init; }
}

/// <summary>A survivor (player character) from a <c>System/*.upl</c> file.</summary>
public sealed record SurvivorInfo
{
	public string Name { get; init; }
	public string Title { get; init; }
	public string Mesh { get; init; }
	public (string Ref, string Type)[] Skins { get; init; } = [];
}

internal static class NpcCatalog
{
	/// <summary>KF's four Zed editions (class suffixes) and the names shown for them.</summary>
	static readonly (string Suffix, string Edition)[] Editions = [("_STANDARD", "Standard"), ("_CIRCUS", "Circus"), ("_HALLOWEEN", "Halloween"), ("_XMAS", "Christmas")];

	/// <summary>Zed types by class prefix, with their display names and specials.</summary>
	static readonly Dictionary<string, (string Title, ZedSpecial Special)> Types = new( StringComparer.OrdinalIgnoreCase )
	{
		["ZombieClot"] = ("Clot", ZedSpecial.Grab),
		["ZombieGorefast"] = ("Gorefast", ZedSpecial.Charge),
		["ZombieCrawler"] = ("Crawler", ZedSpecial.Leap),
		["ZombieStalker"] = ("Stalker", ZedSpecial.Cloak),
		["ZombieBloat"] = ("Bloat", ZedSpecial.Bile),
		["ZombieSiren"] = ("Siren", ZedSpecial.Scream),
		["ZombieHusk"] = ("Husk", ZedSpecial.Fireball),
		["ZombieScrake"] = ("Scrake", ZedSpecial.Rage),
		["ZombieFleshPound"] = ("Fleshpound", ZedSpecial.Rage),
		["ZombieBoss"] = ("Patriarch", ZedSpecial.Patriarch),
	};

	/// <summary>Clips for each special's trigger, by Zed type. Only those the model has are used.</summary>
	/// <summary>
	/// Zeds that attack on the move, with the trigger their upper-body clips use and the chance of a moving attack.
	/// In KF these play on channel 1 from <c>FireRootBone</c> and don't hold the Zed still (<c>AnimNeedsWait</c>):
	/// <list type="bullet">
	/// <item>Scrake and Fleshpound: every swing (<c>DoAnimAction</c>; the Scrake's <c>SawingLoop</c> keeps walking it
	/// at the target).</item>
	/// <item>Gorefast: only while charging (<c>RunningState</c>), 20% of swings (<c>ClawAndMove</c>, Normal
	/// difficulty).</item>
	/// <item>Bloat: 40% of its vomits (<c>ZombieBarfMoving</c>, Normal difficulty).</item>
	/// </list>
	/// </summary>
	internal static readonly Dictionary<string, (string Trigger, float Chance)> MovingAttacks = new( StringComparer.OrdinalIgnoreCase )
	{
		["ZombieScrake"] = ("attack_move", 1f),
		["ZombieFleshPound"] = ("attack_move", 1f),
		["ZombieGorefast"] = ("attack_move", 0.2f),
		["ZombieBloat"] = ("bile_move", 0.4f),
	};

	/// <summary>KF's Gorefast charges at 1.875 times its speed (<c>RunningState.BeginState</c>).</summary>
	internal const float GorefastChargeScale = 1.875f;

	static readonly Dictionary<string, Dictionary<string, string>> SpecialClips = new( StringComparer.OrdinalIgnoreCase )
	{
		["ZombieCrawler"] = new() { ["leap"] = "ZombieSpring" },
		["ZombieBloat"] = new() { ["bile"] = "ZombieBarf" },
		["ZombieSiren"] = new() { ["scream"] = "Siren_Scream" },
		["ZombieHusk"] = new() { ["fireball"] = "ShootBurns" },
		["ZombieScrake"] = new() { ["rage"] = "ChargeF" },
		["ZombieFleshPound"] = new() { ["rage"] = "PoundRage" },
		["ZombieBoss"] = new() { ["minigun"] = "FireMG", ["minigun_start"] = "PreFireMG", ["rocket"] = "PreFireMissile", ["heal"] = "Heal", ["impale"] = "MeleeImpale" },
	};

	// The upper-body clips for a type's moving attack: its melee clips, or the Bloat's vomit.
	static Dictionary<string, string[]> MovingClips( string type, string[] attacks )
	{
		if ( !MovingAttacks.TryGetValue( type, out var moving ) ) return new();
		string[] clips = moving.Trigger == "bile_move" ? [SpecialClips[type]["bile"]] : attacks;
		return new() { [moving.Trigger] = clips };
	}

	public static List<ZedInfo> Zeds( ScriptClasses classes )
	{
		var result = new List<ZedInfo>();
		foreach ( var name in classes.Names.OrderBy( n => n, StringComparer.OrdinalIgnoreCase ) )
		{
			var edition = Editions.FirstOrDefault( e => name.EndsWith( e.Suffix, StringComparison.OrdinalIgnoreCase ) );
			if ( edition.Suffix is null ) continue;
			var type = Types.Keys.FirstOrDefault( t => name.StartsWith( t + "_", StringComparison.OrdinalIgnoreCase ) );
			if ( type is null ) continue;
			var zed = classes.Get( name );
			if ( zed is null || zed.IsAbstract || zed.Package != "KFChar" ) continue;
			var mesh = zed.ObjectRef( "MeshRef" ) ?? zed.ObjectRef( "Mesh" );
			if ( mesh is null ) continue;

			var (title, special) = Types[type];
			string Clip( string key ) => zed.String( key ) is { Length: > 0 } v ? v : null;
			var attacks = zed.Elements( "MeleeAnims", 4 ).Select( ScriptClass.Unquote ).Where( a => !string.IsNullOrEmpty( a ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
			var hits = zed.Elements( "HitAnims", 4 ).Select( ScriptClass.Unquote ).Where( a => !string.IsNullOrEmpty( a ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
			float speed = zed.Float( "GroundSpeed", 100 );
			result.Add( new ZedInfo
			{
				ClassName = zed.Name,
				Type = type,
				Edition = edition.Edition,
				Title = edition.Edition == "Standard" ? title : $"{title} ({edition.Edition})",
				Mesh = GameMount.ModelPath( mesh ),
				Skins = special == ZedSpecial.Cloak ? UncloakedSkins( zed ) : WeaponSkins( zed ),
				Health = zed.Float( "Health", 100 ),
				Speed = speed,
				MeleeDamage = zed.Float( "MeleeDamage", 10 ),
				MeleeRange = zed.Float( "MeleeRange", 40 ),
				DrawScale = zed.Float( "DrawScale", 1 ),
				CollisionHeight = zed.Float( "CollisionHeight", 44 ),
				CollisionRadius = zed.Float( "CollisionRadius", 26 ),
				PivotZ = zed.Struct( "PrePivot" ).TryGetValue( "Z", out var pivot ) ? ScriptClass.ParseFloat( pivot, 0 ) : 0,
				StunsRemaining = (int)zed.Float( "StunsRemaining", -1 ),
				StunTime = zed.Float( "StunTime", 1 ),
				MovingAttackChance = MovingAttacks.TryGetValue( type, out var moving ) ? moving.Chance : 0,
				DeathEffect = zed.ObjectRef( "BileExplosion" ),
				BurnEffect = zed.ObjectRef( "BurnEffect" ),
				Special = special,
				Animations = new NpcAnimations
				{
					Idle = Clip( "IdleRestAnim" ) ?? Clip( "IdleWeaponAnim" ),
					Walk = Clip( "MovementAnims(0)" ) ?? Clip( "WalkAnims(0)" ),
					// The Gorefast's charge swaps in ZombieRun (its PostNetReceive).
					Run = special switch { ZedSpecial.Charge => "ZombieRun", _ => type.Equals( "ZombieFleshPound", StringComparison.OrdinalIgnoreCase ) ? "PoundRun" : null },
					WalkSpeed = speed * Units.InchesPerUnit,
					RunSpeed = speed * Units.InchesPerUnit * (special == ZedSpecial.Charge ? GorefastChargeScale : 2),
					Attacks = attacks,
					MovingClips = MovingClips( type, attacks ),
					Hits = hits,
					DirectionalHits = [Clip( "KFHitFront" ) ?? "HitReactionF", Clip( "KFHitBack" ) ?? "HitReactionB", Clip( "KFHitLeft" ) ?? "HitReactionL", Clip( "KFHitRight" ) ?? "HitReactionR"],
					Specials = SpecialClips.TryGetValue( type, out var clips ) ? clips : new(),
				},
				MoanSound = GameMount.SoundPath( zed.ObjectRef( "MoanVoice" ) ),
				MeleeHitSound = GameMount.SoundPath( zed.ObjectRef( "MeleeAttackHitSound" ) ),
				PainSound = GameMount.SoundPath( zed.ObjectRef( "HitSound(0)" ) ),
				// The Bloat pops (its PlayDyingSound) rather than playing DeathSound.
				DeathSound = GameMount.SoundPath( special == ZedSpecial.Bile ? "KF_EnemiesFinalSnd.Bloat_DeathPop" : zed.ObjectRef( "DeathSound(0)" ) ),
				ChallengeSound = GameMount.SoundPath( zed.ObjectRef( "ChallengeSound(0)" ) ),
			} );
		}
		return result;
	}

	/// <summary>
	/// Stalkers default to their cloak shader; KF swaps in the plain skin when one uncloaks (<c>UncloakStalker</c>).
	/// <see cref="Components.KfZed"/> fades the model for the cloak instead, so it needs the plain skin in both slots.
	/// </summary>
	static (string Ref, string Type)[] UncloakedSkins( ScriptClass c )
	{
		var skin = c.CodeAssignment( "Skins[0]", "Combiner" );
		return skin is null ? WeaponSkins( c ) : [(skin, "Combiner"), (skin, "Combiner")];
	}

	static (string Ref, string Type)[] WeaponSkins( ScriptClass c )
	{
		var skins = c.Elements( "Skins", 8 );
		return skins.Select( s => (ScriptClass.ParseObject( s ), ScriptClass.ParseObjectType( s )) ).ToArray();
	}

	/// <summary>Every <c>Player=(...)</c> entry in <c>System/*.upl</c>: KF's playable characters, seasonal and DLC ones included.</summary>
	public static List<SurvivorInfo> Survivors( BaseFileSystem files )
	{
		var result = new List<SurvivorInfo>();
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		if ( !files.DirectoryExists( "System" ) ) return result;
		foreach ( var file in files.FindFile( "System", "*.upl" ).OrderBy( f => f, StringComparer.OrdinalIgnoreCase ) )
		{
			foreach ( var line in files.ReadAllText( $"System/{file}" ).Split( '\n' ) )
			{
				var trimmed = line.Trim();
				if ( !trimmed.StartsWith( "Player=", StringComparison.OrdinalIgnoreCase ) ) continue;
				var fields = ScriptClass.ParseStruct( trimmed["Player=".Length..] );
				if ( !fields.TryGetValue( "DefaultName", out var name ) || !fields.TryGetValue( "Mesh", out var mesh ) ) continue;
				name = ScriptClass.Unquote( name );
				if ( !seen.Add( name ) ) continue;
				var body = fields.GetValueOrDefault( "BodySkin" );
				var face = fields.GetValueOrDefault( "FaceSkin" );
				result.Add( new SurvivorInfo
				{
					Name = name,
					Title = name.Replace( "__", "_" ).Replace( '_', ' ' ),
					Mesh = GameMount.ModelPath( ScriptClass.ParseObject( mesh ) ),
					// KF's xPawn puts the body skin in slot 0 and the face (head) skin in slot 1.
					Skins = [(ScriptClass.ParseObject( body ), null), (ScriptClass.ParseObject( face ), null)],
				} );
			}
		}
		return result;
	}

	/// <summary>Survivors use the shared soldier animation set; the 9mm set matches the pistol they hold.</summary>
	public static readonly NpcAnimations SurvivorAnimations = new()
	{
		Idle = "Idle_Single9mm",
		Walk = "WalkF_Single9mm",
		Run = "JogF_Single9mm",
		// Animation playback speeds, in inches per second (the soldier walk and jog cover about 117 and 300 uu/s).
		WalkSpeed = Units.Inches( 117 ),
		RunSpeed = Units.Inches( 300 ),
		Hits = ["HitF_Single9mm", "HitB_Single9mm", "HitL_Single9mm"],
		// SingleAttachment's FireAnims: played when the survivor's gun fires (see KfWeapon.Fire).
		Attacks = ["Fire_Single9mm"],
		// Every set KF_Soldier_Trip has for the weapons in this mount.
		WeaponSets =
		[
			"Single9mm", "Dual9mm", "Revolver", "DualRevolver", "MP5", "MP7", "Kriss", "Mac10", "Thompson", "AK47", "M4", "M4203",
			"SCAR", "M14", "M14_EBR", "Bullpup", "Fal_Acog", "Winchester", "Crossbow", "M99", "Cheetah", "Shotgun", "HuntingShotgun",
			"Benelli", "KSG", "AA12", "Flamethrower", "LAW", "M79", "M32_MGL", "HuskGun", "Vlad9000", "SingleFlare", "DualFlare",
			"Knife", "Pipe", "Axe", "Katana", "Chainsaw", "scythe",
		],
	};
}
