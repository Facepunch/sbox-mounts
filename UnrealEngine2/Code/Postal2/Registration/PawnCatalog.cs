using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed partial class PawnCatalog
{
	sealed record Entry( string Owner, string File, UnrealPackage Package, UnrealPackage.Export Export, string Parent );
	internal sealed record Defaults
	{
		public string Model, HeadClass, Head, HeadSkin, CoreAnimation, HeadBone = "MALE01 head";
		public Vector3 HeadOffset, HeadScale = Vector3.One;
		public string Idle = "stand", Walk = "walk", Turn, Run = "run", Death = "Die";
		public bool IntegratedHead;
		public bool CanCarryFirearms => BystanderResponse && Walk is not null && Idle == "s_base1";
		public byte DrawType, CharacterType;
		public bool ForbidRagdoll;
		public string KarmaRig;
		public string StaticModel, BoltModel;
		public Vector3 PrePivot;
		public Rotation? RelativeRotation;
		public PawnPrefab.Attachment[] Boltons, CollisionBoltons;
		public string CollisionClass, CollisionModel;
		public Accessory[] Accessories = [];
		public float DamageScale = 1;
		public bool Immune, Complains, Female, Cop, CowBoss;
		public int HeadSkinIndex;
		public float Armor, HeadRatio, RifleHeadScale;
		public string Shield;
		public float HeadDrawScale = 1, AnthraxScale = 1;
		public Vector2 PainInterval;
		public float IdleChance;
		public string[] HitPoses;
		public float HitStrength = 1;
		public string Surface = "flesh", Controller;
		public string[] WalkSteps, RunSteps, DeathSounds, IdleSounds;
		public Vector2 IdleInterval;
		public float FireScale = 1, ShockScale = 1;
		public string Dialog, Gang, HateGangTag, MeanBark, Whimper, MouthBone;
		public int BiteDamage;
		public float PounceRate;
		public bool NoExtendedAnims, CannotTrain, IgnoresSenses, IgnoresHearing, Feline;
		public float GroundSpeedMax, PounceSpeed;
		public string Hiss, Sniff, Purr, CatPickupSound;
		public string[] Meows;
		public float Stomach;
		public bool Feminine, Ghetto;
		public int AnimGroup;
		public float FemWalkPct, GhettoWalkPct, GhettoFemWalkPct;
		public bool IgnoresIgnition, RunsFromFire, ShakesOffFire, TakesHitsWithoutDamage, SuperChamp;
		public bool CanIgnite => !Immune && !CowBoss && !IgnoresIgnition && FireScale > 0;
		public bool CanPatFire => CanIgnite && PersonController && !Animal && Walk is not null && FireScale < 1;
		public string VomitSequence => (BystanderResponse || PoliceResponse) && !Immune ? (Feminine ? "sf_vomitt2" : "s_vomit") : null;
		public string[] NauseaSounds, VomitSounds;
		public int NotifyTime;
		public bool ReportsDeath;
		public float SafeRange, PainThreshold, FriendDamageThreshold;
		public float ReportLooksRadius, SwitchWeaponFrequency;
		public bool PlayerHater, RiotMode, FriendlyCatCalls;
		public MountedPawn.VoiceLine[] RecognizesEnemy;
		public bool IgnoresTalker, RecognizesTaintedFood, TellsOffPetitioners, RefusesDonations, PlayerIsEnemy, PlayerIsFriend, BystanderResponse, GunCrazy, PersonController, DogFriend, SparesDogFriends;
		public MountedPawn.GreetingDialogue Greeting, SmallTalk;
		public MountedPawn.InsultDialogue InsultReplies;
		public float Talkative, Confidence, TalkBeforeFighting;
		public byte ViolenceTolerance;
		public float DonutLove, Conscience, Courage, Rebel, Curiosity, Patience, Anger, Temper, Reactivity;
		public MountedPawn.VoiceLine[] Carnage;
		public MountedPawn.VoiceLine[] Hmm, AfterEating, Disgusted;
		public string[] KickDead;
		public string[] Screams, FireScreams, CallCat, HateCat, AttackAnimal;
		public MountedPawn.VoiceLine[] Surprised, PhotoReaction, WetReaction, TellOffLines;
		public MountedPawn.PoliceCommands PoliceCommands;
		public MountedPawn.PetitionDialogue PetitionReplies;
		public string[] Equipment;
		public int CloseWeaponIndex, FarWeaponIndex;
		public float WeaponChangeDistance;
		public bool Trained, Authority, FriendOfAuthority, Animal, PoliceResponse;
		public string ExtraAnimation;
		public string[] LinkedAnimations;
		public string[] HurtSounds = [], Barks = [], Growls = [], BitingSounds = [];
		public string[] Skins, BodyChoices, HeadChoices, BodyPackages, HeadPackages;
		public float Acceleration, Speed, WalkingPct, TrottingPct, Health, Radius, Height, Scale = 1, WalkRate = 1, TrotRate, RunRate = 2.5f, ScaredRunRate;
	}

	internal record struct Accessory( string Bone, string Mesh, string StaticMesh, string Skin, float Scale, bool OnHead, bool Inactive );

	internal static readonly string[] LaughGestures = ["s_laugh", "pl_laugh2", "pl_laugh3"];
	readonly Dictionary<string, Entry> entries = new( StringComparer.OrdinalIgnoreCase );

	internal void Index( string owner, string file, UnrealPackage package )
	{
		foreach ( var export in package.Exports )
		{
			if ( export.Class != 0 || export.Super == 0 ) continue;
			var name = package.Names[export.Object.Name];
			entries.Add( $"{owner}/{name}", new( owner, file, package, export, package.ObjectPath( export.Super, owner ) ) );
		}
	}

	internal void Register( MountContext context, BaseFileSystem files, GameMount mount, Weapons.WeaponCatalog weapons )
	{
		var voices = new Dictionary<string, VoiceGroup[]>( StringComparer.OrdinalIgnoreCase );
		var rigs = new Dictionary<string, Base.KarmaRig>( StringComparer.OrdinalIgnoreCase );
		foreach ( var directory in new[] { "KarmaData", "Paradise Lost/KarmaData" } )
		{
			foreach ( var file in files.FindFile( directory, "*.ka" ).OrderBy( name => name, StringComparer.OrdinalIgnoreCase ) )
			{
				using var stream = files.OpenRead( $"{directory}/{file}" );
				foreach ( var rig in Base.KarmaRig.Read( stream, Units.GameplayMassPerKarmaMass ) ) rigs[rig.Name] = rig;
			}
		}
		var appearances = new Chameleon( mount );
		var resolved = new Dictionary<string, Defaults>( StringComparer.OrdinalIgnoreCase );
		if ( entries.ContainsKey( "BasePeople/Dude" ) ) mount.PlayerVisibilityRange = Resolve( "BasePeople/Dude" ).ReportLooksRadius * Units.InchesPerUnit;
		mount.GunshotRange = Resolve( "Postal2Game/GunfireMarker" ).Radius;
		if ( entries.ContainsKey( "MoreGame/AnimalAttackMarker" ) ) mount.AnimalAttackRange = Resolve( "MoreGame/AnimalAttackMarker" ).Radius;
		var bodyMarker = Resolve( "Postal2Game/DeadBodyMarker" );
		mount.DeadBodyMarker = (bodyMarker.Radius, bodyMarker.NotifyTime);
		var witnessRange = Resolve( "Postal2Game/PawnShotMarker" ).Radius;
		foreach ( var key in entries.Keys )
		{
			var family = Family( key );
			if ( family is null ) continue;
			bool person = family == "BasePeople/PersonPawn";
			var data = Resolve( key );
			string[] headSkins = null;
			bool staticHead = false;
			var headRotation = Rotation.From( 0, 90, 90 );
			if ( person && data.HeadClass is not null && entries.ContainsKey( data.HeadClass ) && Resolve( data.HeadClass ) is { DrawType: 8, StaticModel: not null } rigid )
			{
				staticHead = true;
				headRotation = rigid.RelativeRotation ?? headRotation;
				data = data with { Head = rigid.StaticModel, HeadOffset = data.HeadOffset - headRotation * (rigid.PrePivot * data.HeadScale) };
			}
			if ( person && !staticHead && !data.IntegratedHead && (data.Head is null || data.HeadSkin is null) )
			{
				if ( appearances.Resolve( data ) is { } appearance ) data = appearance;
				else if ( data.HeadClass is not null && entries.ContainsKey( data.HeadClass ) && Resolve( data.HeadClass ) is { Model: not null, Skins.Length: > 0 } head )
				{
					data = data with { Head = head.Model };
					headSkins = head.Skins;
				}
				else continue;
			}
			var name = key[(key.LastIndexOf( '/' ) + 1)..];
			if ( data.Model is null || (data.Walk is not null && (data.Speed <= 0 || data.WalkingPct <= 0 || data.Radius <= 0 || data.Height <= 0)) ) continue;
			var rigName = data.KarmaRig ?? (person ? data.CharacterType switch
			{
				1 => "Avg_Big_Skel", 2 => "Avg_Fat_Skel", 3 => "Avg_Fem_Skel", 4 => "Avg_Mini_Skel", _ => "Avg_Dude_Skel"
			} : null);
			if ( rigName is not null && !data.ForbidRagdoll && rigs.TryGetValue( rigName, out var rig ) ) mount.SetRagdoll( data.Model, rig );
			var title = name.EndsWith( "Pawn" ) ? name[..^4] : name;
			var id = person ? key : name;
			var graph = $"animations/npcs/{id}.ag";
			var farGun = person ? weapons.PreferredFirearm( data.Equipment, data.WeaponChangeDistance > 0 ? data.FarWeaponIndex : -1 ) : null;
			var closeGun = farGun is not null && data.WeaponChangeDistance > 0 ? weapons.PreferredFirearm( data.Equipment, data.CloseWeaponIndex ) : farGun;
			string alternateWalk = null;
			if ( person && data.Idle == "s_base1" && data.Walk == "s_walk1" )
			{
				var (primary, alternate, fraction) = (data.NoExtendedAnims, data.Feminine, data.Ghetto) switch
				{
					(true, _, _) => ("holding_walk", null, 0f),
					(_, true, true) => ("sf_walk1", "sf_walk3", data.GhettoFemWalkPct),
					(_, true, false) => ("sf_walk2", "pl_s_catwalk", data.FemWalkPct),
					(_, false, true) => ("s_walk3", null, data.GhettoWalkPct),
					_ => ("s_walk1", "s_walk4", 0f)
				};
				data = data with { Walk = primary, WalkingPct = fraction > 0 ? fraction : data.WalkingPct };
				if ( data.AnimGroup != -1 ) alternateWalk = alternate;
			}
			var walk = data.Speed * data.WalkingPct;
			string death = null;
			if ( data.Death is not null )
			{
				death = $"animations/npcs/{id}_death.ag";
				context.Add( ResourceType.AnimationGraph, death, new DeathGraph( data.Model, data.Death, data.CoreAnimation ) );
			}
			if ( data.HeadClass is not null && entries.ContainsKey( data.HeadClass ) && data.HeadSkin is not null )
			{
				var head = Resolve( data.HeadClass );
				headSkins = new string[Math.Max( head.HeadSkinIndex + 1, head.Skins?.Length ?? 0 )];
				head.Skins?.CopyTo( headSkins, 0 );
				headSkins[head.HeadSkinIndex] = data.HeadSkin;
			}
			if ( (person || data.CowBoss) && (!data.Immune || data.Complains) )
			{
				var skin = System.IO.Path.GetFileName( data.HeadSkin ?? "" );
				var coded = skin.Length > 5 && skin[3..5] == "__";
				var female = coded ? char.ToUpperInvariant( skin[0] ) == 'F' : data.Female;
				var voice = female ? "DialogFemale" : "DialogMale";
				var variant = coded ? char.ToUpperInvariant( skin[1] ) switch { 'B' => "Black", 'M' => "Mex", _ => "" } : "";
				var dialog = data.Cop ? (female ? "BasePeople/DialogFemaleCop" : "BasePeople/DialogMaleCop")
					: data.Dialog ?? $"BasePeople/{voice}{variant}";
				var lines = Voice( dialog, files, mount, voices );
				data = data with { HurtSounds = lines[0].Paths, Screams = lines[1].Paths, FireScreams = lines[23].Paths, Surprised = lines[2].Lines, PhotoReaction = lines[3].Lines,
					PetitionReplies = new( Agreement: lines[4].Lines, Apology: lines[5].Lines, Refusal: lines[6].Lines, Bothered: lines[7].Lines ), WetReaction = lines[8].Lines, NauseaSounds = lines[9].Paths, VomitSounds = lines[10].Paths,
					InsultReplies = new( lines[20].Lines, lines[21].Lines, lines[22].Paths ), AttackAnimal = lines[19].Paths, CallCat = lines[15].Paths, HateCat = lines[16].Paths, TellOffLines = lines[14].Lines, Greeting = new( Questions: lines[11].Lines, Replies: lines[12].Lines, FollowUps: lines[13].Lines ),
					SmallTalk = new( Questions: lines[17].Lines, Replies: lines[14].Lines, FollowUps: lines[18].Lines ),
					RecognizesEnemy = lines[data.PlayerHater ? 34 : 33].Lines, Hmm = lines[31].Lines, AfterEating = lines[32].Lines, Disgusted = lines[28].Lines, KickDead = lines[30].Paths, Carnage = lines[29].Lines, PoliceCommands = new( Freeze: lines[24].Lines, DropWeapon: lines[25].Lines, Disobeyed: lines[26].Lines, PouringGas: lines[27].Lines ) };
			}
			if ( data.Controller is not null && entries.ContainsKey( data.Controller ) )
			{
				var controller = Resolve( data.Controller );
				if ( data.PounceRate > 0 && !data.Immune )
					data = data with { BiteDamage = controller.BiteDamage, MouthBone = controller.MouthBone };
				data = data with { IgnoresTalker = controller.IgnoresTalker, RecognizesTaintedFood = controller.RecognizesTaintedFood, IgnoresIgnition = controller.IgnoresIgnition, SparesDogFriends = controller.SparesDogFriends, TellsOffPetitioners = controller.TellsOffPetitioners, RefusesDonations = controller.RefusesDonations, PersonController = controller.PersonController, BystanderResponse = controller.BystanderResponse, PoliceResponse = controller.PoliceResponse, CollisionBoltons = controller.CollisionBoltons ?? data.CollisionBoltons, CollisionClass = controller.CollisionClass ?? data.CollisionClass,
					SwitchWeaponFrequency = controller.SwitchWeaponFrequency, RunsFromFire = controller.RunsFromFire, ShakesOffFire = controller.ShakesOffFire, SuperChamp = controller.SuperChamp, HurtSounds = controller.HurtSounds.Length > 0 ? controller.HurtSounds : data.HurtSounds, IdleSounds = controller.IdleSounds ?? data.IdleSounds,
					FriendlyCatCalls = controller.FriendlyCatCalls, CatPickupSound = controller.CatPickupSound, IdleInterval = controller.IdleInterval == default ? data.IdleInterval : controller.IdleInterval,
					PainInterval = controller.PainInterval == default ? data.PainInterval : controller.PainInterval, DeathSounds = controller.DeathSounds ?? data.DeathSounds };
			}
			if ( data.CollisionClass is not null && entries.ContainsKey( data.CollisionClass ) )
				data = data with { CollisionModel = Resolve( data.CollisionClass ).StaticModel };
			string[] gestures = data.TellsOffPetitioners ? ["s_angry", "s_midfinger"] : data.Feline ? ["hiss", "sniff"] : data.VomitSequence is { } vomit ? [vomit] : [];
			if ( data.BystanderResponse && !data.NoExtendedAnims && !data.TellsOffPetitioners )
				gestures = [.. gestures, "s_angry", "s_midfinger", .. LaughGestures];
			if ( data.BiteDamage > 0 ) gestures = [.. gestures, "limp"];
			if ( data.BystanderResponse && !data.NoExtendedAnims ) gestures = [.. gestures, "body_kick"];
			if ( data.CanPatFire ) gestures = [.. gestures, "s_flames"];
			bool humanEscape = data.PersonController && data.Idle == "s_base1" && !data.Animal;
			var run = humanEscape && data.Run == "s_run1a" ? (data.Feminine ? "sf_run2" : "s_run2") : data.Run;
			string[] scaredRuns = humanEscape ? (data.Feminine ? ["sf_run1", "sf_run1a", "sf_run2"] : ["s_run1t1", "s_run1t2"])
				: data.ScaredRunRate > 0 ? ["run_scared"] : null;
			context.Add( ResourceType.AnimationGraph, graph, new LocomotionGraph( data.Model, walk, data.Speed * data.TrottingPct, data.TrotRate, data.Speed,
				data.Idle, data.Walk, alternateWalk, data.Turn, run, data.WalkRate, data.RunRate, humanEscape ? data.RunRate : data.ScaredRunRate, scaredRuns, data.CoreAnimation, person && data.Idle == "s_base1" && !data.Immune, data.HitPoses, data.BiteDamage > 0 || data.ShakesOffFire ? data.PounceRate : 0, farGun is not null || data.CanCarryFirearms, data.Trained, data.ExtraAnimation, data.LinkedAnimations, gestures, data.Feline, data.BystanderResponse && !data.NoExtendedAnims ) );
			var prefab = new PawnPrefab( title, data, graph, death, headSkins ?? [data.HeadSkin],
				new Transform( data.HeadOffset, headRotation, data.HeadScale * data.HeadDrawScale ), staticHead, closeGun, farGun, witnessRange, weapons.VomitStream );
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{id}.prefab", prefab );
		}

		string Family( string key )
		{
			while ( entries.TryGetValue( key, out var entry ) )
			{
				if ( key is "BasePeople/Dude" or "AWPStuff/CatRocketPawn" or "People/CatGrenadePawn"
					or "AWPStuff/AWPDoghousePawn" or "PLPawns/MutantDoghousePawn" ) break;
				if ( entry.Parent is "BasePeople/PersonPawn" or "Postal2Game/AnimalPawn" ) return entry.Parent;
				key = entry.Parent;
			}
			return null;
		}

		Defaults Resolve( string key )
		{
			if ( resolved.TryGetValue( key, out var result ) ) return result;
			var (owner, file, package, export, parent) = entries[key];
			var data = parent != "Engine/Actor" && entries.ContainsKey( parent ) ? Resolve( parent ) with { } : new Defaults();
			switch ( key )
			{
				case "Postal2Game/PersonController": data.PersonController = true; break;
				case "AWPawns/AWCowHeadGaryController": data.IgnoresIgnition = true; break;
				case "Postal2Holidays/HotBitch": data.FireScale = 0; break;
				case "AWPStuff/SuperChamp": data.TakesHitsWithoutDamage = true; break;
				case "AIPack/CatController": case "AIPack/DogController": data.RunsFromFire = true; break;
				case "AWPStuff/SuperChampController": data.ShakesOffFire = true; data.SuperChamp = true; break;
				case "Postal2Game/AnimalPawn": data.Animal = true; break;
				case "PLPawns/PLZombieController": data.TellsOffPetitioners = true; break;
				case "PLPawns/FarciiController": data.RefusesDonations = true; break;
				case "People/AWCatController": data.FriendlyCatCalls = true; break;
				case "People/AWDogController": data.SparesDogFriends = true; break;
				case "AIPack/RWSController": case "AWPawns/AWRWSController": data.RecognizesTaintedFood = true; break;
				case "AIPack/RobberController": data.IgnoresTalker = true; break;
				case "AIPack/BystanderController": data.BystanderResponse = true; break;
				case "AIPack/PoliceController": data.PoliceResponse = true; break;
				case "AIPack/MilitaryController": case "AWPawns/AWMilitaryController": data.PoliceResponse = false; break;
				case "PLPawns/MutantChamp": data.HitPoses = []; data.TrotRate = data.ScaredRunRate = data.PounceRate = 0; break;
				case "Postal2Holidays/EasterBunny": case "PLPawns/SlimBitch":
					data.HitPoses = []; break; // These pawns override the inherited hit animation with an empty handler.
				case "AWPawns/AWHeadDogPawn": data.Immune = true; break;
				case "BasePeople/Police": data.Cop = true; break;
				case "PLPawns/LawmenBase": data.Cop = false; data.Dialog = "PLPawns/DialogMaleLawmen"; break;
				case "People/DogPawn": data.KarmaRig = "P2Dog"; data.HitPoses = ["stand"]; data.IdleChance = 0.5f; data.TrotRate = 4; data.ScaredRunRate = 2.5f; data.PounceRate = 2; break;
				case "People/AWCatPawn": data.Sniff = null; break; // PlayInvestigate only plays the animation.
				case "People/CatPawn": data.Feline = true; data.KarmaRig = "P2Cat"; data.IdleChance = 1; data.Death = "death"; data.TrotRate = 4; break;
				case "PLPawns/MutantDogPawn": data.WalkRate = 0.7f; data.TrotRate = 1.4f; data.RunRate = 1.5f; data.ScaredRunRate = 1.75f; data.PounceRate = 1.5f; break;
				case "PLPawns/LabMonkey": data.Death = "death1"; break;
				case "Postal2Game/P2MoCapPawn":
					data.Death = "s_fall_fore_inplace";
					data.Idle = "s_base1"; data.Walk = "s_walk1"; data.Run = "s_run1a"; data.RunRate = 1;
					break;
				case "PLPawns/ThatFuckingBookcase": data.Surface = "wood"; break;
				case "People/Krotchy": case "PLPawns/PLKrotchy": data.HeadDrawScale = 0.1f; break;
				case "Postal2Holidays/GaryGhost":
					data.HeadDrawScale = 0.1f; data.Immune = true;
					data.Run = "s_run2"; data.Death = null; // The ghost disappears without leaving a body.
					break;
				case "PLPawns/ObeseBitch":
					data.KarmaRig = "BitchDress"; data.Idle = "fatbitch_idle"; data.Walk = "fatbitch_walk"; data.Run = "fatbitch_run";
					data.HeadBone = "Bip001 Head"; data.Death = "Dead";
					break;
				case "PLPawns/MonsterBitch":
					data.FireScale = 0; data.AnthraxScale = 0;
					data.IntegratedHead = true;
					data.Idle = "Idle"; data.Walk = null; data.Run = null; data.Death = "death";
					break;
				case "PLPawns/PartnerPawn": data.Complains = true; data.Immune = true; break;
				case "PLPawns/VendACurePawn":
				case "PLPawns/PartnerPawn_Pisstrap":
					data.IntegratedHead = true;
					data.Surface = "metal";
					data.Idle = "Idle1"; data.Walk = "Run"; data.Run = "Run"; data.Death = "Deactivate_Fall";
					break;
				case "PLPawns/BigMcWillis":
					data.KarmaRig = "McwillisRagdoll";
					data.Immune = true;
					data.Idle = "Idle1"; data.Turn = data.Walk = "Walk"; data.Run = "Walk"; data.Death = null;
					break;
				case "PLPawns/PLMikeJ":
					data.Turn = "cb_walk";
					data.Immune = true;
					data.IntegratedHead = true;
					goto case "AWPawns/AWCowBossPawn";
				case "AWPawns/AWCowBossPawn":
					data.HitPoses = ["cb_idle", "cb_takehit1", "cb_takehit2"]; data.HitStrength = 0.2f; data.CowBoss = true; data.Death = "cb_die"; data.Idle = "cb_idle"; data.Walk = "cb_walk"; data.Run = "cb_charge"; data.RunRate = 1;
					break;
				case "PLPawns/RaptorPawn":
					data.Death = "raptor_die"; data.Idle = "raptor_idle1"; data.Walk = "raptor_walk"; data.Run = "raptor_run"; data.RunRate = 1;
					break;
				case "People/CowPawn": case "People/ElephantPawn":
					data.HitPoses = ["gore"]; data.HitStrength = 0.2f;
					data.Idle = "idle"; data.Run = "charge"; data.RunRate = 1;
					data.WalkRate = key == "People/CowPawn" ? 2.25f : 1;
					break;
				case "AWPawns/AWCowPawn":
					data.HitPoses = ["stand"]; data.HitStrength = 0.2f; data.IdleChance = 0.4f;
					data.Idle = "stand"; data.Run = "run"; data.WalkRate = 1;
					break;
			}
			using var stream = files.OpenRead( file );
			using var reader = new ExportReader( stream, package, export );
			reader.SeekClassDefaults();
			while ( reader.ReadTag( out var tag ) )
			{
				switch ( tag.Name )
				{
					case "BaseEquipment" when tag.Type == 9:
						data.Equipment = reader.ReadArray( tag, () =>
						{
							string weapon = null;
							while ( reader.ReadTag( tag, out var field ) )
							{
								if ( field.Name.Equals( "WeaponClass", StringComparison.OrdinalIgnoreCase ) ) weapon = ReadObject();
								stream.Position = field.End;
							}
							return weapon;
						} );
						break;
					case "CloseWeaponIndex": data.CloseWeaponIndex = reader.ReadByte(); break;
					case "FarWeaponIndex": data.FarWeaponIndex = reader.ReadByte(); break;
					case "WeapChangeDist": data.WeaponChangeDistance = reader.ReadSingle(); break;
					case "NotifyTime": data.NotifyTime = reader.ReadInt32(); break;
					case "bReportDeath": data.ReportsDeath = tag.BoolValue; break;
					case "bIgnoresSenses": data.IgnoresSenses = tag.BoolValue; break;
					case "bIgnoresHearing": data.IgnoresHearing = tag.BoolValue; break;
					case "bNoExtendedAnims": data.NoExtendedAnims = tag.BoolValue; break;
					case "bCannotTrain": data.CannotTrain = tag.BoolValue; break;
					case "bIsTrained": data.Trained = tag.BoolValue; break;
					case "Stomach": data.Stomach = reader.ReadSingle(); break;
					case "AnimGroupUsed": data.AnimGroup = reader.ReadInt32(); break;
					case "FemWalkPct": data.FemWalkPct = reader.ReadSingle(); break;
					case "GhettoWalkPct": data.GhettoWalkPct = reader.ReadSingle(); break;
					case "GhettoFemWalkPct": data.GhettoFemWalkPct = reader.ReadSingle(); break;
					case "bIsGhetto": data.Ghetto = tag.BoolValue; break;
					case "bIsFeminine": data.Feminine = tag.BoolValue; break;
					case "SafeRangeMin": data.SafeRange = reader.ReadSingle(); break;
					case "SwitchWeaponFreq": data.SwitchWeaponFrequency = reader.ReadSingle(); break;
					case "bGunCrazy": data.GunCrazy = tag.BoolValue; break;
					case "Rebel": data.Rebel = reader.ReadSingle(); break;
					case "TalkBeforeFighting": data.TalkBeforeFighting = reader.ReadSingle(); break;
					case "Talkative": data.Talkative = reader.ReadSingle(); break;
					case "Curiosity": data.Curiosity = reader.ReadSingle(); break;
					case "Confidence": data.Confidence = reader.ReadSingle(); break;
					case "ViolenceRankTolerance": data.ViolenceTolerance = reader.ReadByte(); break;
					case "Anger": data.Anger = reader.ReadSingle(); break;
					case "Reactivity": data.Reactivity = reader.ReadSingle(); break;
					case "Temper": data.Temper = reader.ReadSingle(); break;
					case "Patience": data.Patience = reader.ReadSingle(); break;
					case "DonutLove": data.DonutLove = reader.ReadSingle(); break;
					case "Conscience": data.Conscience = reader.ReadSingle(); break;
					case "Cajones": data.Courage = reader.ReadSingle(); break;
					case "PainThreshold": data.PainThreshold = reader.ReadSingle(); break;
					case "Gang" when tag.Type == 13: data.Gang = reader.ReadText( tag.End - stream.Position ); break;
					case "HateGangTag" when tag.Type == 13: data.HateGangTag = reader.ReadText( tag.End - stream.Position ); break;
					case "bDogFriend": data.DogFriend = tag.BoolValue; break;
					case "ReportLooksRadius": data.ReportLooksRadius = reader.ReadSingle(); break;
					case "bRiotMode": data.RiotMode = tag.BoolValue; break;
					case "bPlayerHater": data.PlayerHater = tag.BoolValue; break;
					case "bPlayerIsEnemy": data.PlayerIsEnemy = tag.BoolValue; break;
					case "bPlayerIsFriend": data.PlayerIsFriend = tag.BoolValue; break;
					case "FriendDamageThreshold": data.FriendDamageThreshold = reader.ReadSingle(); break;
					case "MouthBone": data.MouthBone = reader.ReadObjectName(); break;
					case "PounceDamage" when tag.Type == 2: data.BiteDamage = reader.ReadInt32(); break;
					case "WhimperSound": data.Whimper = ReadSound(); break;
					case "MeanBark": data.MeanBark = ReadSound(); break;
					case "CharacterType": data.CharacterType = reader.ReadByte(); break;
					case "bForbidRagdoll": data.ForbidRagdoll = tag.BoolValue; break;
					case "Mesh": data.Model = ReadModel(); break;
					case "ExtraAnims": data.LinkedAnimations = reader.ReadArray( 1, ReadObject ); break;
					case "ExtraCoopAnims": data.ExtraAnimation = ReadObject(); break;
					case "bAuthorityFigure": data.Authority = tag.BoolValue; break;
					case "bFriendWithAuthority": data.FriendOfAuthority = tag.BoolValue; break;
					case "CoreMeshAnim": data.CoreAnimation = ReadObject(); break;
					case "ChameleonSkins": data.BodyChoices = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ChamelHeadSkins": data.HeadChoices = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ChameleonMeshPkgs": data.BodyPackages = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ChamelHeadMeshPkgs": data.HeadPackages = reader.ReadArray( 1, reader.ReadObjectName ); break;
					case "ShieldStaticMesh": data.Shield = ReadModel(); break;
					case "Armor": data.Armor = reader.ReadSingle(); break;
					case "HEAD_RATIO_OF_FULL_HEIGHT": data.HeadRatio = reader.ReadSingle(); break;
					case "TakesRifleHeadShot": data.RifleHeadScale = reader.ReadSingle(); break;
					case "HeadSkinIndex": data.HeadSkinIndex = reader.ReadInt32(); break;
					case "TakesAnthraxDamage": data.AnthraxScale = reader.ReadSingle(); break;
					case "PainSoundInterval": data.PainInterval = reader.ReadRange( tag ); break;
					case "IdleDialogInterval" or "IdleDialogIntervals": data.IdleInterval = reader.ReadRange( tag ); break;
					case "Purr" or "Meow1" or "Meow2" or "Meow3" when key == "People/CatPawn":
						var idleSounds = new List<string>( data.IdleSounds ?? [] );
						var cue = ReadSound();
						if ( cue is not null )
						{
							idleSounds.Add( cue );
							if ( tag.Name == "Purr" )
							{
								data.Purr = cue;
								idleSounds.Add( cue );
								idleSounds.Add( cue );
							}
							else
							{
								data.Meows ??= new string[3];
								data.Meows[tag.Name[^1] - '1'] = cue;
							}
						}
						data.IdleSounds = idleSounds.ToArray();
						break;
					case "PantSound" when key == "People/DogPawn": data.IdleSounds = [ReadSound()]; break;
					case "CowNormalMoo" when tag.Type == 9: data.IdleSounds = reader.ReadArray( 1, ReadSound ); break;
					case "IdleSounds" when key == "Postal2Holidays/GaryGhostController":
						data.IdleSounds = reader.ReadArray( 1, () => mount.AssetUri( package, "sounds", reader.ReadText( tag.End - stream.Position ).Replace( '.', '/' ), "vsnd" ) ); break;
					case "IdleSounds" when tag.Type == 9: data.IdleSounds = reader.ReadArray( 1, ReadSound ); break;
					case "DeathSounds" when tag.Type == 9: data.DeathSounds = reader.ReadArray( 1, ReadSound ); break;
					case "WalkSteps" when tag.Type == 9: data.WalkSteps = reader.ReadArray( 1, ReadSound ); break;
					case "RunSteps" when tag.Type == 9: data.RunSteps = reader.ReadArray( 1, ReadSound ); break;
					case "ControllerClass": data.Controller = ReadObject(); break;
					case "DialogClass": data.Dialog = ReadObject(); break;
					case "bIsFemale": data.Female = tag.BoolValue; break;
					case "TakesOnFireDamage": data.FireScale = reader.ReadSingle(); break;
					case "TakesShockerDamage": data.ShockScale = reader.ReadSingle(); break;
					case "Barks" or "GrowlSounds" or "BitingSounds" or "HurtSounds" when tag.Type == 5:
						var previous = tag.Name switch { "Barks" => data.Barks, "GrowlSounds" => data.Growls, "BitingSounds" => data.BitingSounds, _ => data.HurtSounds };
						var sounds = new string[System.Math.Max( previous.Length, tag.ArrayIndex + 1 )];
						Array.Copy( previous, sounds, previous.Length );
						sounds[tag.ArrayIndex] = ReadSound();
						if ( tag.Name == "Barks" ) data.Barks = sounds;
						else if ( tag.Name == "GrowlSounds" ) data.Growls = sounds;
						else if ( tag.Name == "BitingSounds" ) data.BitingSounds = sounds;
						else data.HurtSounds = sounds;
						break;
					case "PainSounds" or "CowHurtMoo" when tag.Type == 9: data.HurtSounds = reader.ReadArray( 1, ReadSound ); break;
					case "trumpet" or "Trumpet" when key == "People/ElephantPawn": data.HurtSounds = [ReadSound()]; break;
					case "Scared" when key == "People/CatPawn": data.HurtSounds = [ReadSound()]; break;

					case "PickupSound" when key == "AIPack/CatController": data.CatPickupSound = ReadSound(); break;
					case "Sniff" or "sniff" when key is "People/CatPawn" or "People/DogPawn": data.Sniff = ReadSound(); break;
					case "hiss" or "Hiss" when key == "People/CatPawn": data.Hiss = ReadSound(); break;
					case "DrawType": data.DrawType = reader.ReadByte(); break;
					case "StaticMesh": data.StaticModel = ReadModel(); break;
					case "RelativeRotation": data.RelativeRotation = ReadRotation(); break;
					case "PrePivot": data.PrePivot = ReadPosition(); break;
					case "TakeDamageModifier": data.DamageScale = reader.ReadSingle(); break;
					case "Boltons":
						var parts = new Accessory[System.Math.Max( data.Accessories.Length, tag.ArrayIndex + 1 )];
						Array.Copy( data.Accessories, parts, data.Accessories.Length );
						var part = parts[tag.ArrayIndex];
						while ( reader.ReadTag( tag, out var field ) )
						{
							part = field.Name switch
							{
								"Bone" => part with { Bone = reader.ReadObjectName() },
								"Mesh" => part with { Mesh = ReadModel() },
								"StaticMesh" => part with { StaticMesh = ReadModel() },
								"Skin" => part with { Skin = ReadMaterial() },
								"DrawScale" => part with { Scale = reader.ReadSingle() },
								"bAttachToHead" => part with { OnHead = field.BoolValue },
								"bInActive" => part with { Inactive = field.BoolValue },
								_ => part
							};
							stream.Position = field.End;
						}
						parts[tag.ArrayIndex] = part;
						data.Accessories = parts;
						break;
					case "BookcaseStaticMesh": data.BoltModel = ReadModel(); break;
					case "CollisionBoltonClass": data.CollisionClass = ReadObject(); break;
					case "CollisionBoltons": case "BookcaseBoltons":
					var boltons = reader.ReadArray( 1, () =>
					{
						var transform = new Transform( Vector3.Zero );
						string bone = null;
						float damage = 1;
						while ( reader.ReadTag( tag, out var field ) )
						{
							switch ( field.Name )
							{
								case "DamageMult": damage = reader.ReadSingle(); break;
								case "Scale3D": transform.Scale = reader.ReadVector(); break;
								case "RelLoc": transform.Position = ReadPosition(); break;
								case "RelRot": transform.Rotation = ReadRotation(); break;
								case "BoneName": bone = reader.ReadObjectName(); break;
							}
							stream.Position = field.End;
						}
						return new PawnPrefab.Attachment( bone, transform, damage );
					} );
					if ( tag.Name == "CollisionBoltons" ) data.CollisionBoltons = boltons;
					else data.Boltons = boltons;
					break;
					case "HeadClass": data.HeadClass = ReadObject(); break;
					case "HeadMesh": data.Head = ReadModel(); break;
					case "HeadSkin": data.HeadSkin = ReadMaterial(); break;
					case "HeadScale": data.HeadScale = reader.ReadVector(); break;
					case "ADJUST_RELATIVE_HEAD_X": data.HeadOffset.x = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "ADJUST_RELATIVE_HEAD_Y": data.HeadOffset.y = -reader.ReadSingle() * Units.InchesPerUnit; break;
					case "ADJUST_RELATIVE_HEAD_Z": data.HeadOffset.z = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "Skins": data.Skins = reader.ReadArray( 1, ReadMaterial ); break;
					case "DrawScale": data.Scale = reader.ReadSingle(); break;
					case "AccelRate": data.Acceleration = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "GroundSpeed": data.Speed = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "PounceSpeed": data.PounceSpeed = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "GroundSpeedMax": data.GroundSpeedMax = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "WalkAnimRate": data.WalkRate = reader.ReadSingle(); break;
					case "RunAnimRate": data.RunRate = reader.ReadSingle(); break;
					case "TrottingPct": data.TrottingPct = reader.ReadSingle(); break;
					case "WalkingPct": data.WalkingPct = reader.ReadSingle(); break;
					case "HealthMax": data.Health = reader.ReadSingle(); break;
					case "CollisionRadius": data.Radius = reader.ReadSingle() * Units.InchesPerUnit; break;
					case "CollisionHeight": data.Height = reader.ReadSingle() * 2 * Units.InchesPerUnit; break;
				}
				stream.Position = tag.End;
			}
			return resolved[key] = data;

			Vector3 ReadPosition()
			{
				var v = reader.ReadVector() * Units.InchesPerUnit;
				return new( v.x, -v.y, v.z );
			}
			Rotation ReadRotation()
			{
				const float degrees = 360f / 65536;
				return Rotation.From( -reader.ReadInt32() * degrees, -reader.ReadInt32() * degrees, reader.ReadInt32() * degrees );
			}
			string ReadObject()
			{
				int id = reader.ReadIndex();
				return id == 0 ? null : package.ObjectPath( id, owner );
			}
			string ReadSound() => ReadObject() is { } sound ? mount.AssetUri( package, "sounds", sound, "vsnd" ) : null;
			string ReadModel()
			{
				int id = reader.ReadIndex();
				return id == 0 ? null : $"models/{package.ObjectPath( id, owner )}.vmdl";
			}
			string ReadMaterial()
			{
				int id = reader.ReadIndex();
				return id == 0 ? null : Base.GameMount.MaterialPath( package.ClassName( id ), package.ObjectPath( id, owner ) ) + ".vmat";
			}
		}
	}
}
