using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using SithEngine.Sith;

namespace SithEngine;

public enum SithAiArchetype
{
	Passive,
	Ranged,
	Melee,
	DarkJedi
}

public enum SithNpcBehaviorMode
{
	[Title( "Default (.AI)" )] Default,
	[Title( "Roam" )] Roam,
	[Title( "Sentry" )] Sentry,
	[Title( "Crouch Sentry" )] CrouchSentry,
	[Title( "Passive / Flee" )] Passive,
	[Title( "Sleeping (Map Style)" )] Sleeping
}

public enum SithNpcDifficultyOverride
{
	[Title( "Global (sith_ai_difficulty)" )] UseGlobal,
	[Title( "Easy (.ai0)" )] Easy,
	[Title( "Medium (.ai)" )] Medium,
	[Title( "Hard (.ai2)" )] Hard
}

public enum SithNpcFactionOption
{
	[Title( "Imperial" )] Imperial,
	[Title( "Rebel / Ally" )] Rebel,
	[Title( "Mercenary" )] Mercenary,
	[Title( "Dark Jedi" )] DarkJedi,
	[Title( "Neutral / Civilian" )] Neutral
}

[Title( "Sith NPC" )]
[Category( "Sith Engine" )]
[Library( "sith_npc" )]
public sealed class SithNpc : BaseNpc, Component.ICollisionListener
{
	[ConVar( "sith_ai_difficulty", Help = "JKDF2 NPC difficulty: 0 = Easy (.ai0), 1 = Medium (.ai), 2 = Hard (.ai2)." )]
	public static int GlobalDifficulty { get; set; } = 1;

	[ConVar( "sith_npc_drops", Help = "When enabled, killed JKDF2 NPCs drop usable weapon/item pickups." )]
	public static bool EnableWeaponDrops { get; set; } = true;

	[ConVar( "sith_npc_corpses", Help = "When enabled, killed JKDF2 NPCs leave posed static corpses." )]
	public static bool EnableCorpses { get; set; } = true;

	// --- Retail template & asset identifiers ---
	[Property] public string ActorTemplateName { get; set; }
	[Property] public string Model3doName { get; set; }
	[Property] public string PuppetFileName { get; set; }
	[Property] public string AiFileName { get; set; }
	[Property] public string SoundClassName { get; set; }
	[Property] public string CogProfileName { get; set; }
	[Property] public SithAiArchetype AiArchetype { get; set; } = SithAiArchetype.Ranged;

	// --- Fallback / tuning stats ---
	[Property] public float WalkSpeed { get; set; } = 133f;
	[Property] public float RunSpeed { get; set; } = 240f;
	[Property] public float SightRange { get; set; } = 2000f;
	[Property] public float HearRange { get; set; } = 800f;
	[Property] public float AttackRange { get; set; } = 1600f;
	[Property] public float MeleeRange { get; set; } = 96f;
	[Property] public float AttackDamage { get; set; } = 12f;
	[Property] public float Accuracy { get; set; } = 0.25f;
	[Property] public float ProjectileSpeed { get; set; } = 1600f;
	[Property] public Color BoltColor { get; set; } = new Color( 1f, 0.15f, 0.1f );
	[Property] public bool StartSleeping { get; set; } = false;

	[Property] public GameObject VisualObject { get; set; }
	[Property] public string BlockSoundUrl { get; set; }
	[Property] public string ForceSoundUrl { get; set; }
	[Property] public string HitSoundUrl { get; set; }
	[Property] public string DeathSoundUrl { get; set; }

	// --- ClientEditable Tool Gun Properties: AI Behavior ---
	[Property, Sync, ClientEditable, Title( "Behavior Mode" ), Group( "AI Behavior" ), Description( "Switches the active JKDF2 .AI behavior profile live." )]
	public SithNpcBehaviorMode BehaviorMode { get; set; } = SithNpcBehaviorMode.Default;

	[Property, Sync, ClientEditable, Title( "Difficulty" ), Group( "AI Behavior" ), Description( "Selects Easy (.ai0), Medium (.ai), or Hard (.ai2) tuning." )]
	public SithNpcDifficultyOverride Difficulty { get; set; } = SithNpcDifficultyOverride.UseGlobal;

	[Property, Sync, ClientEditable, Range( 0.25f, 3f ), Step( 0.1f ), Title( "Accuracy Multiplier" ), Group( "AI Behavior" )]
	public float AccuracyScale { get; set; } = 1.0f;

	[Property, Sync, ClientEditable, Range( 0.25f, 2.5f ), Step( 0.1f ), Title( "Sight Range Multiplier" ), Group( "AI Behavior" )]
	public float SightRangeScale { get; set; } = 1.0f;

	[Property, Sync, ClientEditable, Title( "Drop Weapon On Death" ), Group( "AI Behavior" )]
	public bool DropWeaponOnDeath { get; set; } = true;

	// --- ClientEditable Tool Gun Properties: Faction & Hostility ---
	[Property, Sync, ClientEditable, Title( "Faction" ), Group( "Faction & Hostility" )]
	public SithNpcFactionOption NpcFaction { get; set; } = SithNpcFactionOption.Imperial;

	[Property, Sync, ClientEditable, Title( "Hostile To Players" ), Group( "Faction & Hostility" )]
	public bool HostileToPlayers { get; set; } = true;

	[Property, Sync, ClientEditable, Range( 0f, 1f ), Step( 0.05f ), Title( "Ally Friendly Fire" ), Group( "Faction & Hostility" )]
	public float FriendlyFireMultiplier { get; set; } = 0.1f;

	// --- ClientEditable Tool Gun Properties: Health & Resistances ---
	[Property, Sync, ClientEditable, Range( 10f, 5000f ), Step( 10f ), Title( "Max Health" ), Group( "Health & Resistances" )]
	public float EditableMaxHealth { get; set; } = 60f;

	[Property, Sync, ClientEditable, Range( 0f, 3f ), Step( 0.1f ), Title( "Blaster Damage Taken" ), Group( "Health & Resistances" )]
	public float BlasterDamageScale { get; set; } = 1.0f;

	[Property, Sync, ClientEditable, Range( 0f, 3f ), Step( 0.1f ), Title( "Explosive Damage Taken" ), Group( "Health & Resistances" )]
	public float ExplosiveDamageScale { get; set; } = 1.0f;

	[Property, Sync, ClientEditable, Range( 0f, 3f ), Step( 0.1f ), Title( "Lightsaber Damage Taken" ), Group( "Health & Resistances" )]
	public float SaberDamageScale { get; set; } = 2.0f;

	[Property, Sync, ClientEditable, Range( 0f, 3f ), Step( 0.1f ), Title( "Impact / Melee Damage Taken" ), Group( "Health & Resistances" )]
	public float ImpactDamageScale { get; set; } = 1.0f;

	// --- Networked state for smooth proxy rendering ---
	[Sync( SyncFlags.FromHost )] private bool Dying { get; set; }
	[Sync( SyncFlags.FromHost )] private string SyncedBaseClip { get; set; } = "stand";
	[Sync( SyncFlags.FromHost )] private bool SyncedBaseLoop { get; set; } = true;
	[Sync( SyncFlags.FromHost )] private float SyncedBaseRate { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] private float SyncedAimPitch { get; set; }
	[Sync( SyncFlags.FromHost )] private float SyncedTurretYaw { get; set; }
	[Sync( SyncFlags.FromHost )] private float SyncedTurretPitch { get; set; }
	[Sync( SyncFlags.FromHost )] private bool SyncedSaberIgnited { get; set; }
	[Sync( SyncFlags.FromHost )] private bool SyncedPersuasionCloaked { get; set; }

	internal SithMount ContentMount => Sandbox.Mounting.Directory.Get( "jkdf2" ) as SithMount;
	internal SithAiBrain Brain { get; private set; }
	internal SithNpcPuppet Puppet { get; private set; }
	internal SithNpcAudio Audio { get; private set; }
	internal SithNpcWeaponry Weaponry { get; private set; }
	internal SithDarkJedi DarkJedi { get; private set; }
	internal MovementLayer ActiveMovement => Movement ?? Components.Get<MovementLayer>();
	internal NavigationLayer Navigation => Movement as NavigationLayer ?? Components.Get<NavigationLayer>();
	internal bool IsFlyingActor => ActiveMovement is FlyingLayer || _actorTemplate?.IsFlying == true;
	internal bool ExplodesOnDeath => _actorTemplate?.ExplodesOnDeath == true || !string.IsNullOrWhiteSpace( Weaponry?.Profile?.ExplodeTemplateOverride );
	internal float AgentRadius => Components.Get<NavMeshAgent>()?.Radius ?? 16f;

	internal float EffectiveSightRange => Math.Clamp( SightRange * Math.Clamp( SightRangeScale, 0.25f, 2.5f ), 300f, 4800f );
	internal float EffectiveHearRange => Math.Clamp( HearRange * Math.Clamp( SightRangeScale, 0.25f, 2.5f ), 240f, 3200f );
	internal float EffectiveAccuracy => Math.Clamp( Accuracy * Math.Clamp( AccuracyScale, 0.1f, 3f ), 0.05f, 0.98f );

	private SithActorTemplate _actorTemplate;
	private float _visualBaseZ;
	private TimeUntil _finishDeath;
	private bool _initializedRuntime;
	private bool _lastHitWasSaber;
	private float _lastHitDamage;
	private bool _wasAirborne;
	private float _airborneMinVelZ;
	private Vector3 _lastStepPos;
	private float _stepDistance;
	private bool _stepLeftNext;

	// Change tracking for live [ClientEditable] Tool Gun edits.
	private SithNpcBehaviorMode _appliedBehaviorMode;
	private SithNpcDifficultyOverride _appliedDifficulty;
	private int _appliedGlobalDifficulty;
	private SithNpcFactionOption _appliedFaction;
	private bool _appliedHostileToPlayers;
	private float _appliedEditableMaxHealth;
	private float _appliedSightRangeScale;

	protected override void OnStart()
	{
		base.OnStart();

		if ( VisualObject.IsValid() )
			_visualBaseZ = VisualObject.LocalPosition.z;

		if ( Animation.IsValid() )
			Animation.TurnsBody = false;

		InitializeRuntimeSystems();
	}

	private void InitializeRuntimeSystems()
	{
		if ( _initializedRuntime )
			return;
		_initializedRuntime = true;

		var mount = ContentMount;
		if ( mount?.Templates is { } cat )
		{
			string tplKey = !string.IsNullOrWhiteSpace( ActorTemplateName )
				? ActorTemplateName
				: InferTemplateNameFromAssets( Model3doName, AiFileName );
			if ( !string.IsNullOrWhiteSpace( tplKey ) && cat.TryGetActor( tplKey, out _actorTemplate ) )
				ActorTemplateName = tplKey;
		}

		Audio = new SithNpcAudio( this );
		Audio.Initialize( mount, !string.IsNullOrWhiteSpace( SoundClassName ) ? SoundClassName : _actorTemplate?.SoundClass );

		Puppet = new SithNpcPuppet( this );
		Puppet.Initialize(
			mount,
			Renderer,
			!string.IsNullOrWhiteSpace( Model3doName ) ? Model3doName : _actorTemplate?.Model3do,
			!string.IsNullOrWhiteSpace( PuppetFileName ) ? PuppetFileName : _actorTemplate?.Puppet,
			_actorTemplate?.MinHeadPitch ?? -60f,
			_actorTemplate?.MaxHeadPitch ?? 60f );
		Puppet.OnMarker += HandlePuppetMarker;

		Weaponry = new SithNpcWeaponry( this );
		var profile = SithActorProfile.Resolve(
			!string.IsNullOrWhiteSpace( CogProfileName ) ? CogProfileName : _actorTemplate?.Cog,
			ActorTemplateName );
		Weaponry.Initialize( mount, _actorTemplate, profile );

		if ( AiArchetype == SithAiArchetype.DarkJedi )
		{
			DarkJedi = new SithDarkJedi( this );
			DarkJedi.Initialize( mount, ActorTemplateName );
		}

		Brain = new SithAiBrain( this );

		_lastStepPos = WorldPosition;

		if ( Networking.IsHost )
		{
			// Lift newly spawned air-flying droids/creatures off the floor (skip WaterOnly swimmers!).
			if ( ActiveMovement is FlyingLayer flyer && flyer.Bounds != FlyingLayer.FlyingBounds.WaterOnly )
			{
				var groundTr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8f, WorldPosition + Vector3.Down * 24f )
					.WithoutTags( "trigger", "noclip", "npc", "player" )
					.IgnoreGameObjectHierarchy( GameObject )
					.Run();
				if ( groundTr.Hit )
					WorldPosition = groundTr.EndPosition + Vector3.Up * Math.Clamp( flyer.HoverHeight, 36f, 84f );
			}

			ApplyDifficultyAndBehavior( initialSpawn: true );
			ApplyFactionSettings();
			ApplyEditableHealth( initialSpawn: true );
			SyncSensesSettings();
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( !_initializedRuntime )
			InitializeRuntimeSystems();

		if ( !Networking.IsHost )
		{
			Puppet?.UpdateProxy( SyncedBaseClip, SyncedBaseLoop, SyncedBaseRate, SyncedAimPitch, SyncedTurretYaw, SyncedTurretPitch );
			DarkJedi?.UpdateProxy( SyncedSaberIgnited, SyncedPersuasionCloaked, Time.Delta );
			return;
		}

		if ( Dying )
		{
			Audio?.MaintainHoverLoop( false, WorldPosition );
			DarkJedi?.UpdateHost( alive: false, Time.Delta );
			SyncedSaberIgnited = false;
			SyncedPersuasionCloaked = false;
			Puppet?.UpdateLocomotion( Vector3.Zero, WorldRotation, isGrounded: true, isCrouching: false, isTurningInPlace: false, turnSign: 0f, isDying: true );
			if ( _finishDeath )
				FinishDeath();
			return;
		}

		CheckEditableChanges();
		Audio?.MaintainHoverLoop( true, WorldPosition );
		DarkJedi?.UpdateHost( alive: true, Time.Delta );
		if ( DarkJedi is not null )
		{
			SyncedSaberIgnited = DarkJedi.IsIgnited;
			SyncedPersuasionCloaked = DarkJedi.IsCloaked;
		}

		var vel = Animation.IsValid() && Animation.MoveVelocity.LengthSquared > 1f
			? Animation.MoveVelocity
			: Brain.FallbackVelocity;

		bool grounded = IsFlyingActor || !IsAirborne;
		if ( !IsFlyingActor && _actorTemplate?.IsImmobile != true )
		{
			UpdateAirborneAudio( vel, !IsAirborne );
			UpdateStrideFootsteps( vel, !IsAirborne );
		}

		Puppet?.UpdateLocomotion(
			vel,
			WorldRotation,
			grounded,
			Brain.IsCrouching,
			Brain.IsTurningInPlace,
			Brain.TurnSign,
			isDying: false );

		// Replicate animation state for proxy clients.
		if ( Puppet is not null )
		{
			SyncedBaseClip = Puppet.CurrentBaseClip;
			SyncedBaseLoop = Renderer.IsValid() && Renderer.Sequence.Looping;
			SyncedBaseRate = Renderer.IsValid() ? Renderer.PlaybackRate : 1f;
			SyncedAimPitch = Brain.Modes.HasFlag( SithAiMode.TargetVisible ) && Brain.CombatTarget.IsValid()
				? ComputePitchTo( SithAiBrain.GetTargetAimPoint( Brain.CombatTarget ) )
				: 0f;
			if ( Puppet.HasTurretJoints )
			{
				SyncedTurretYaw = Brain.TurretYaw;
				SyncedTurretPitch = Brain.TurretPitch;
			}
		}
	}

	protected override void Think()
	{
		if ( Dying || !_initializedRuntime || Brain is null )
			return;

		Brain.Tick( Time.Delta );
	}

	internal void NotifyAwarenessEvent( in SithAwarenessEntry entry )
	{
		if ( !Networking.IsHost || Dying || Brain is null )
			return;

		Brain.EmitEvent( SithAiEvent.Sound, new SithAiEventData
		{
			SourceObject = entry.Source,
			Awareness = entry,
			Position = entry.Position
		} );
	}

	internal void NotifyTargetedByProjectile( GameObject projectile, Vector3 origin, Vector3 direction )
	{
		if ( !Networking.IsHost || Dying || Brain is null )
			return;

		Brain.EmitEvent( SithAiEvent.Targeted, new SithAiEventData
		{
			SourceObject = projectile,
			Position = origin,
			Direction = direction
		} );
	}

	void Component.ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || Dying || Brain is null )
			return;

		var other = collision.Other.GameObject;
		if ( !other.IsValid() )
			return;

		if ( other.Components.GetInAncestorsOrSelf<PlayerController>().IsValid() ||
			other.Components.GetInAncestorsOrSelf<BaseNpc>().IsValid() )
		{
			Brain.EmitEvent( SithAiEvent.Touched, new SithAiEventData { SourceObject = other.Root } );
		}
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();

		var factionStr = MapFactionToString( NpcFaction );
		if ( !string.Equals( Faction, factionStr, StringComparison.OrdinalIgnoreCase ) )
			Faction = factionStr;

		if ( NpcFaction == SithNpcFactionOption.Neutral )
		{
			SetRelationship( "player", HostileToPlayers ? Disposition.Hostile : Disposition.Neutral );
			SetRelationship( "sith_imperial", Disposition.Neutral );
			SetRelationship( "sith_rebel", Disposition.Neutral );
			SetRelationship( "sith_mercenary", Disposition.Neutral );
			SetRelationship( "sith_darkjedi", Disposition.Neutral );
			return;
		}

		if ( NpcFaction == SithNpcFactionOption.Rebel )
		{
			SetRelationship( "player", HostileToPlayers ? Disposition.Hostile : Disposition.Friendly );
			SetRelationship( "sith_rebel", Disposition.Friendly );
			SetRelationship( "sith_imperial", Disposition.Hostile );
			SetRelationship( "sith_darkjedi", Disposition.Hostile );
			SetRelationship( "sith_mercenary", Disposition.Hostile );
			return;
		}

		if ( NpcFaction == SithNpcFactionOption.Imperial || NpcFaction == SithNpcFactionOption.DarkJedi )
		{
			SetRelationship( "sith_imperial", Disposition.Friendly );
			SetRelationship( "sith_darkjedi", Disposition.Friendly );
			SetRelationship( "sith_rebel", Disposition.Hostile );
			SetRelationship( "sith_mercenary", Disposition.Hostile );
			SetRelationship( "player", HostileToPlayers ? Disposition.Hostile : Disposition.Neutral );
			return;
		}

		// Mercenary
		SetRelationship( "sith_mercenary", Disposition.Friendly );
		SetRelationship( "sith_rebel", Disposition.Hostile );
		SetRelationship( "sith_imperial", Disposition.Hostile );
		SetRelationship( "sith_darkjedi", Disposition.Hostile );
		SetRelationship( "player", HostileToPlayers ? Disposition.Hostile : Disposition.Neutral );
	}

	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );

		if ( e.Cancelled || Dying )
			return;

		var tags = e.DamageInfo.Tags;

		// Friendly-fire damping between allied NPCs (OpenJKDF2 sithActor.c:179 default 0.1x).
		if ( e.Instigator.IsValid() &&
			e.Instigator != GameObject &&
			e.Instigator.Components.GetInAncestorsOrSelf<BaseNpc>().IsValid() &&
			GetRelationship( e.Instigator ).Disposition == Disposition.Friendly )
		{
			e.AcceptedDamage *= Math.Clamp( FriendlyFireMultiplier, 0f, 1f );
		}

		// Dark Jedi frontal blaster deflection inside OnDamaging so health/blood never misfire.
		if ( AiArchetype == SithAiArchetype.DarkJedi &&
			DarkJedi?.IsDamageWindowOpen != true &&
			(Brain?.IsBlockingSaber == true || DarkJedi?.IsIgnited == true) &&
			tags.Contains( "bullet" ) &&
			IsFacingPosition( e.DamageInfo.Position ) &&
			Game.Random.Float( 0f, 1f ) < 0.62f )
		{
			e.Cancelled = true;
			TriggerNetworkedAction( Puppet?.HasSubmode( Puppet.ArmedMode, "block" ) == true ? "block" : "hit", 0.35f );
			BroadcastPlaySound( BlockSoundUrl, WorldPosition + Vector3.Up * 44f, 0.9f, -1f, -1f );

			if ( !Application.IsDedicatedServer && Scene is not null )
			{
				var sparkGo = new GameObject( true, "DarkJediDeflectSparks" ) { WorldPosition = e.DamageInfo.Position };
				var fx = sparkGo.AddComponent<SithSaberSparksEffect>();
				fx.SparkType = SithSaberSparkType.Saber;
				fx.HitNormal = WorldRotation.Forward;
			}

			if ( e.DamageInfo.Weapon.IsValid() &&
				e.DamageInfo.Weapon.Components.Get<SithProjectile>() is { IsValid: true } proj )
			{
				var reflectDir = e.Instigator.IsValid()
					? (SithAiBrain.GetTargetAimPoint( e.Instigator ) - proj.WorldPosition).Normal
					: WorldRotation.Forward;
				proj.ReflectFromNpc( GameObject, reflectDir );
			}
			return;
		}

		// Damage-type multipliers (Retail actor_*.cog + ClientEditable overrides).
		float mult;
		if ( tags.Contains( "saber" ) )
			mult = MathF.Max( 0f, SaberDamageScale );
		else if ( tags.Contains( "blast" ) || tags.Contains( "explosion" ) || tags.Contains( "fire" ) )
			mult = MathF.Max( 0f, ExplosiveDamageScale );
		else if ( tags.Contains( "bullet" ) || tags.Contains( "energy" ) )
			mult = MathF.Max( 0f, BlasterDamageScale );
		else if ( tags.Contains( "melee" ) || tags.Contains( "impact" ) )
			mult = MathF.Max( 0f, ImpactDamageScale );
		else
			mult = 1f;

		e.AcceptedDamage *= mult;
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		if ( Dying )
			return;

		_lastHitWasSaber = e.DamageInfo.Tags.Contains( "saber" );
		_lastHitDamage = e.AcceptedDamage;
		DarkJedi?.OnDamaged( e.AcceptedDamage );

		Brain?.EmitEvent( SithAiEvent.Damaged, new SithAiEventData
		{
			SourceObject = e.Instigator,
			Position = e.DamageInfo.Position
		} );

		if ( Health >= 1f )
		{
			// OpenJKDF2 sithActor.c: flinch chance = damage * 0.05 (upper-body overlay, doesn't freeze legs).
			if ( Game.Random.Float( 0f, 1f ) < Math.Clamp( e.AcceptedDamage * 0.05f, 0.15f, 0.85f ) )
				TriggerNetworkedAction( "hit", 0.22f );

			Audio?.PlayHurt( e.DamageInfo, Health, EyePosition );
		}
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		Dying = true;
		Brain?.StopMovement();
		Brain?.CancelPendingJump();
		Weaponry?.CancelPendingShot();

		// OpenJKDF2 sithActor_KillActor: emit Channel 0 death awareness (5.0 JKU) alerting nearby guards to the killer!
		SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.Noise, EyePosition, death.Instigator, 5.0f, GameObject, 2.0f, StimulusKinds.Death );

		bool violentDeath = _lastHitDamage >= 25f || _lastHitWasSaber;
		Audio?.PlayDeath( violentDeath, EyePosition );

		// Retail actor_st.cog / actor_io.cog weapon drop & 5% Stormtrooper lightsaber arm dismemberment.
		var profile = Weaponry?.Profile;
		bool dismemberedArm = _lastHitWasSaber &&
			profile is { SaberDismemberChance: > 0f } &&
			Game.Random.Float( 0f, 1f ) < profile.SaberDismemberChance;

		if ( dismemberedArm )
		{
			BroadcastAmputateJoint( 5 );
			var armPos = Puppet.TryGetJointBoneTransform( 5, out var armTx ) ? armTx.Position : WorldPosition + Vector3.Up * 46f;
			Weaponry.SpawnSeveredLimb( armPos );
		}

		var dropPos = Puppet.TryGetPrimaryWeaponBoneTransform( out var weapTx )
			? weapTx.Position
			: WorldPosition + Vector3.Up * 36f + WorldRotation.Forward * 14f;

		// Retail actor_ry.cog: 30% chance on Ree-Yees death to drop a live 3-second ticking +spec_grenade!
		if ( profile is { DropLiveGrenadeOnDeath: true } &&
			Game.Random.Float( 0f, 1f ) < profile.DropLiveGrenadeChance )
		{
			Weaponry.SpawnLiveDeathGrenade( dropPos );
		}
		else if ( profile is not null && (Weaponry.HasWeapon || profile.DropWeaponType is not null) )
		{
			if ( profile.AmputateWeaponOnDeath && !dismemberedArm )
				BroadcastAmputateJoint( 3 );

			if ( profile.DropWeaponType is not null )
				Weaponry.SpawnDeathDrop( dropPos );
		}

		if ( ExplodesOnDeath )
		{
			Weaponry?.SpawnDeathExplosion( EyePosition );
			if ( profile is { EjectPilotOnDeath: true } )
				_ = EjectAtstPilotAsync( WorldPosition + Vector3.Up * 24f, WorldRotation );

			// Pure explosive mechanical units (turrets/probe/remote/sentry) vanish immediately on detonation.
			if ( _actorTemplate?.ExplodesOnDeath == true )
			{
				_finishDeath = 0.05f;
				return true;
			}
		}

		float deathDur = Puppet?.PlayDeath( violentDeath ) ?? 0.8f;
		BroadcastPlayDeath( violentDeath );
		_finishDeath = Math.Clamp( deathDur + 0.15f, 0.55f, 4.5f );
		return true;
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		if ( EnableCorpses && Puppet is not null && _actorTemplate?.ExplodesOnDeath != true )
			Puppet.SpawnStaticCorpse( WorldPosition, WorldRotation, _visualBaseZ, 25f );

		base.OnDeath( death );
	}

	private async Task EjectAtstPilotAsync( Vector3 spawnPos, Rotation spawnRot )
	{
		if ( !Networking.IsHost || Scene is null )
			return;

		// Retail actor_atst.cog: 45% live Imperial Commando, 15% live Repeater Commando, 40% pilot perishes in blast.
		float roll = Game.Random.Float( 0f, 1f );
		if ( roll >= 0.60f )
			return;

		string pilotId = roll < 0.45f ? "imperial_commando" : "imperial_commando_repeater";
		var prefab = await ResourceLibrary.LoadAsync<PrefabFile>( $"mount://jkdf2/entities/npcs/{pilotId}.prefab" );
		if ( prefab is null || Scene is null || !Scene.IsValid() )
			return;

		var pilotGo = GameObject.Clone( prefab, new Transform( spawnPos, spawnRot ) );
		pilotGo.NetworkSpawn( true, null );
	}

	protected override GameObject CreateRagdoll() => null;

	protected override void OnDestroy()
	{
		Audio?.StopFallingScream();
		Audio?.StopHoverLoop();
		DarkJedi?.Cleanup();
		base.OnDestroy();
	}

	internal void PerformDarkJediSaberStrike( GameObject target, int comboIndex, float damage )
	{
		string clip = (comboIndex % 3) switch
		{
			1 => Puppet.HasSubmode( Puppet.ArmedMode, "fire2" ) ? "fire2" : "fire",
			2 => Puppet.HasSubmode( Puppet.ArmedMode, "fire3" ) ? "fire3" : "fire",
			_ => "fire"
		};

		TriggerNetworkedAction( clip, 0.45f );
		Audio?.PlayWeaponFire( altFire: comboIndex > 0, EyePosition );

		if ( !target.IsValid() || target.WorldPosition.Distance( WorldPosition ) > MeleeRange * 1.35f )
			return;

		foreach ( var dmg in target.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
		{
			var info = new DamageInfo( damage, GameObject, GameObject )
			{
				Position = SithAiBrain.GetTargetAimPoint( target )
			};
			info.Tags.Add( "saber" );
			info.Tags.Add( "melee" );
			dmg.OnDamage( info );
		}
	}

	internal void PerformForcePush( GameObject target )
	{
		if ( !target.IsValid() )
			return;

		var origin = WorldPosition + Vector3.Up * 40f;
		BroadcastPlaySound( ForceSoundUrl, origin, 0.9f, -1f, -1f );
		TriggerNetworkedAction( Puppet.HasSubmode( Puppet.ArmedMode, "fire3" ) ? "fire3" : "fire", 0.5f );

		float dist = target.WorldPosition.Distance( WorldPosition );
		if ( dist > 380f )
			return;

		float falloff = 1f - (dist / 380f);
		foreach ( var dmg in target.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
		{
			var info = new DamageInfo( 12f * falloff + 4f, GameObject, GameObject )
			{
				Position = target.WorldPosition
			};
			info.Tags.Add( "force" );
			info.Tags.Add( "blast" );
			dmg.OnDamage( info );
		}

		var pushDir = (target.WorldPosition - WorldPosition).WithZ( 0f );
		if ( pushDir.LengthSquared > 1e-4f )
		{
			var impulse = (pushDir.Normal + Vector3.Up * 0.35f).Normal * (380f * falloff);
			if ( target.Components.Get<PlayerController>() is { IsValid: true } pc && pc.Body.IsValid() )
				pc.Body.Velocity += impulse;
			else if ( target.Components.Get<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb )
				rb.Velocity += impulse;
		}
	}

	internal void TriggerNetworkedAction( string submode, float minLockSeconds = 0.25f, bool allowUpperOverlay = true )
	{
		if ( Puppet is null )
			return;

		Puppet.TriggerAction( submode, minLockSeconds, allowUpperOverlay );
		if ( Networking.IsHost )
			BroadcastAction( submode, minLockSeconds, allowUpperOverlay );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastAction( string submode, float minLockSeconds, bool allowUpperOverlay )
	{
		if ( Networking.IsHost || Puppet is null )
			return;

		Puppet.TriggerAction( submode, minLockSeconds, allowUpperOverlay );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastPlayDeath( bool violent )
	{
		if ( Networking.IsHost || Puppet is null )
			return;

		Puppet.PlayDeath( violent );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastAmputateJoint( int pupJointType )
	{
		Puppet?.AmputateJoint( pupJointType );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void BroadcastPlaySound( string soundUrl, Vector3 position, float volume, float minRadius, float maxRadius )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( soundUrl ) )
			return;

		var handle = SithMount.PlaySoundAtPosition( soundUrl, position, volume );
		if ( handle.IsValid() )
		{
			if ( minRadius > 0f ) handle.MinDistance = minRadius;
			if ( maxRadius > 0f ) handle.Distance = maxRadius;
		}
	}

	private void HandlePuppetMarker( int markerType )
	{
		if ( !Networking.IsHost )
			return;

		switch ( markerType )
		{
			case 1:
				Audio?.PlayFootstep( left: true, running: false, GetGroundSurfaceTag(), WorldPosition );
				break;
			case 2:
				Audio?.PlayFootstep( left: false, running: false, GetGroundSurfaceTag(), WorldPosition );
				break;
			case 8:
				Audio?.PlayFootstep( left: true, running: true, GetGroundSurfaceTag(), WorldPosition );
				break;
			case 9:
				Audio?.PlayFootstep( left: false, running: true, GetGroundSurfaceTag(), WorldPosition );
				break;
			case 3:
				Weaponry?.HandleFireMarker();
				break;
			case 4:
			case 5:
			case 14:
				DarkJedi?.HandleSaberMarker( markerType );
				break;
			case 10:
				Audio?.PlayCorpseHit( WorldPosition );
				break;
			case 11:
				Brain?.ExecutePendingJump( 1f );
				break;
			case 12:
				Brain?.ExecutePendingJump( 1.35f );
				break;
		}
	}

	private void CheckEditableChanges()
	{
		int globalDiff = Math.Clamp( GlobalDifficulty, 0, 2 );
		if ( BehaviorMode != _appliedBehaviorMode ||
			Difficulty != _appliedDifficulty ||
			(Difficulty == SithNpcDifficultyOverride.UseGlobal && globalDiff != _appliedGlobalDifficulty) )
		{
			ApplyDifficultyAndBehavior( initialSpawn: false );
		}

		if ( NpcFaction != _appliedFaction || HostileToPlayers != _appliedHostileToPlayers )
			ApplyFactionSettings();

		if ( MathF.Abs( EditableMaxHealth - _appliedEditableMaxHealth ) > 0.1f )
			ApplyEditableHealth( initialSpawn: false );

		if ( MathF.Abs( SightRangeScale - _appliedSightRangeScale ) > 0.01f )
			SyncSensesSettings();
	}

	private void ApplyDifficultyAndBehavior( bool initialSpawn )
	{
		_appliedBehaviorMode = BehaviorMode;
		_appliedDifficulty = Difficulty;
		_appliedGlobalDifficulty = Math.Clamp( GlobalDifficulty, 0, 2 );

		int diff = Difficulty switch
		{
			SithNpcDifficultyOverride.Easy => 0,
			SithNpcDifficultyOverride.Medium => 1,
			SithNpcDifficultyOverride.Hard => 2,
			_ => _appliedGlobalDifficulty
		};

		var mount = ContentMount;
		string aiName = ResolveAiFileNameForBehavior( BehaviorMode );
		var ai = mount?.FindAiFile( aiName, diff );

		if ( ai is not null )
		{
			float scale = mount?.UnitScale ?? 400f;
			SightRange = Math.Clamp( ai.SightDist * scale, 600f, 3600f );
			HearRange = Math.Clamp( ai.HearDist * scale, 300f, 2400f );
			Accuracy = ai.Accuracy > 0f ? ai.Accuracy : Accuracy;
		}

		// Apply retail difficulty HP multiplier only on initial spawn before manual EditableMaxHealth edits.
		if ( initialSpawn && _actorTemplate is not null )
		{
			float diffHpMult = diff switch
			{
				0 => 0.8f,
				2 => 1.2f,
				_ => 1.0f
			};
			float baseHp = _actorTemplate.Health > 0f ? _actorTemplate.Health : EditableMaxHealth;
			EditableMaxHealth = MathF.Round( baseHp * diffHpMult );
		}

		bool sleep = BehaviorMode == SithNpcBehaviorMode.Sleeping || (initialSpawn && StartSleeping);
		if ( initialSpawn )
			Brain.Initialize( mount, _actorTemplate, ai, sleep );
		else
			Brain.LoadAiClass( ai, sleep );

		SyncSensesSettings();
	}

	private string ResolveAiFileNameForBehavior( SithNpcBehaviorMode mode )
	{
		string baseAi = !string.IsNullOrWhiteSpace( AiFileName )
			? AiFileName
			: (!string.IsNullOrWhiteSpace( _actorTemplate?.AiClass ) ? _actorTemplate.AiClass : "stdefault.ai");

		var mount = ContentMount;
		string low = baseAi.ToLowerInvariant();
		string stem = low.EndsWith( ".ai" ) ? low[..^3] : low;
		foreach ( string suffix in new[] { "default", "roam", "sentry", "crouch", "patrol", "random" } )
		{
			if ( stem.Length > suffix.Length && stem.EndsWith( suffix, StringComparison.Ordinal ) )
			{
				stem = stem[..^suffix.Length];
				break;
			}
		}
		string shortPrefix = low.Length >= 2 ? low[..2] : "st";

		string TryVariant( string suffix, string fallback )
		{
			if ( mount?.Archives is { } arc )
			{
				string fullCandidate = $"{stem}{suffix}.ai";
				if ( arc.TryFindByName( fullCandidate, out _, "misc/ai", "ai" ) )
					return fullCandidate;

				string shortCandidate = $"{shortPrefix}{suffix}.ai";
				if ( !shortCandidate.Equals( fullCandidate, StringComparison.OrdinalIgnoreCase ) &&
					arc.TryFindByName( shortCandidate, out _, "misc/ai", "ai" ) )
					return shortCandidate;
			}
			return fallback;
		}

		return mode switch
		{
			SithNpcBehaviorMode.Roam => TryVariant( "roam", "stroam.ai" ),
			SithNpcBehaviorMode.Sentry => TryVariant( "sentry", "stsentry.ai" ),
			SithNpcBehaviorMode.CrouchSentry => TryVariant( "crouch", "stcrouch.ai" ),
			SithNpcBehaviorMode.Passive => "noweapon.ai",
			_ => baseAi
		};
	}

	private void ApplyFactionSettings()
	{
		_appliedFaction = NpcFaction;
		_appliedHostileToPlayers = HostileToPlayers;
		Faction = MapFactionToString( NpcFaction );
		ResetRelationships();
		SetupRelationships();
	}

	private void ApplyEditableHealth( bool initialSpawn )
	{
		float targetMax = Math.Clamp( EditableMaxHealth, 10f, 5000f );
		if ( initialSpawn || MaxHealth <= 0f )
		{
			MaxHealth = targetMax;
			Health = targetMax;
		}
		else
		{
			float ratio = Math.Clamp( Health / MaxHealth, 0f, 1f );
			MaxHealth = targetMax;
			Health = MathF.Max( 1f, targetMax * ratio );
		}
		_appliedEditableMaxHealth = EditableMaxHealth;
	}

	private void SyncSensesSettings()
	{
		_appliedSightRangeScale = SightRangeScale;
		if ( !Senses.IsValid() )
			return;

		Senses.SightRange = EffectiveSightRange;
		Senses.HearingRange = EffectiveHearRange;
		Senses.FieldOfView = Brain?.AiClass?.Fov ?? 180f;
	}

	private void UpdateAirborneAudio( Vector3 vel, bool grounded )
	{
		if ( !grounded )
		{
			_wasAirborne = true;
			_airborneMinVelZ = MathF.Min( _airborneMinVelZ, vel.z );
			Audio?.MaintainFallingScream( vel.z < -480f, EyePosition );
			return;
		}

		if ( _wasAirborne )
		{
			_wasAirborne = false;
			Audio?.MaintainFallingScream( false, EyePosition );
			if ( _airborneMinVelZ < -140f )
			{
				Audio?.PlayLanding( -_airborneMinVelZ, GetGroundSurfaceTag(), WorldPosition );
				if ( Puppet?.HasSubmode( Puppet.ArmedMode, "land" ) == true )
					TriggerNetworkedAction( "land", 0.18f, allowUpperOverlay: false );
			}
			_airborneMinVelZ = 0f;
		}
	}

	private void UpdateStrideFootsteps( Vector3 vel, bool grounded )
	{
		var pos = WorldPosition;
		float delta = (pos - _lastStepPos).WithZ( 0f ).Length;
		_lastStepPos = pos;

		if ( !grounded || Brain.IsCrouching )
		{
			_stepDistance = 0f;
			return;
		}

		float horizSpeed = vel.WithZ( 0f ).Length;
		if ( horizSpeed < 30f )
		{
			_stepDistance = 0f;
			return;
		}

		_stepDistance += delta;
		bool running = horizSpeed >= 195f;
		float stride = running ? 78f : 56f;
		if ( _stepDistance < stride )
			return;

		_stepDistance -= stride;
		_stepLeftNext = !_stepLeftNext;
		Audio?.PlayFootstep( _stepLeftNext, running, GetGroundSurfaceTag(), pos );
	}

	private string GetGroundSurfaceTag()
	{
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 12f, WorldPosition + Vector3.Down * 24f )
			.WithoutTags( "trigger", "noclip", "npc", "player" )
			.IgnoreGameObjectHierarchy( GameObject )
			.Run();

		if ( tr.Hit && tr.GameObject.IsValid() )
		{
			var tags = tr.GameObject.Tags;
			if ( tags.Has( "water" ) ) return "water";
			if ( tags.Has( "metal" ) || tags.Has( "grate" ) ) return "metal";
			if ( tags.Has( "dirt" ) || tags.Has( "sand" ) || tags.Has( "grass" ) || tags.Has( "mud" ) ) return "earth";
		}

		return "hard";
	}

	private float ComputePitchTo( Vector3 worldPos )
	{
		var delta = worldPos - EyePosition;
		float horiz = delta.WithZ( 0f ).Length;
		if ( horiz < 8f )
			return 0f;
		return MathF.Atan2( delta.z, horiz ) * (180f / MathF.PI);
	}

	private bool IsFacingPosition( Vector3 pos )
	{
		var toPos = (pos - WorldPosition).WithZ( 0f );
		if ( toPos.LengthSquared < 1e-4f )
			return true;

		return Vector3.Dot( WorldRotation.Forward.WithZ( 0f ).Normal, toPos.Normal ) > 0.15f;
	}

	public static string MapFactionToString( SithNpcFactionOption option ) => option switch
	{
		SithNpcFactionOption.Rebel => "sith_rebel",
		SithNpcFactionOption.Mercenary => "sith_mercenary",
		SithNpcFactionOption.DarkJedi => "sith_darkjedi",
		SithNpcFactionOption.Neutral => "sith_neutral",
		_ => "sith_imperial"
	};

	public static SithNpcFactionOption ParseFactionOption( string faction ) => (faction ?? string.Empty).ToLowerInvariant() switch
	{
		"sith_rebel" => SithNpcFactionOption.Rebel,
		"sith_mercenary" => SithNpcFactionOption.Mercenary,
		"sith_darkjedi" => SithNpcFactionOption.DarkJedi,
		"sith_neutral" => SithNpcFactionOption.Neutral,
		_ => SithNpcFactionOption.Imperial
	};

	private static string InferTemplateNameFromAssets( string model3do, string aiFile )
	{
		var mdl = (model3do ?? string.Empty).ToLowerInvariant();
		if ( mdl.StartsWith( "ky" ) ) return null;
		if ( mdl == "st.3do" ) return "stormtroop";
		if ( mdl == "s2.3do" ) return "stormtroop2";
		if ( mdl == "s3.3do" ) return "stormtroop3";
		if ( mdl == "s4.3do" ) return "stormtroop4";
		if ( mdl == "io.3do" ) return "iofficer";
		if ( mdl == "ic.3do" ) return "icommando";
		if ( mdl == "icrpt.3do" ) return "icommandorpt";
		if ( mdl == "at.3do" ) return "atst";
		if ( mdl == "tur1.3do" ) return "boxturret";
		if ( mdl == "tur4.3do" ) return "boxturret4";
		if ( mdl == "tur2.3do" ) return "roundturret";
		if ( mdl == "pb.3do" ) return "probedroid";
		if ( mdl == "remo.3do" ) return "remote";
		if ( mdl == "rs.3do" ) return "robotsentry";
		if ( mdl == "mn.3do" ) return "man1";
		if ( mdl == "m2.3do" ) return "man2";
		if ( mdl == "wm.3do" ) return "woman1";
		if ( mdl == "w2.3do" ) return "woman2";
		if ( mdl == "ugalt.3do" ) return "ug";
		if ( mdl == "pd.3do" ) return "powerdroid";
		if ( mdl == "r2.3do" ) return "r2";
		if ( mdl == "r5.3do" ) return "r5";
		if ( mdl == "mb.3do" ) return "mousebot";
		if ( mdl == "c3.3do" ) return "seethreepio";
		if ( mdl == "kd.3do" ) return "kelldragon";
		if ( mdl == "my.3do" ) return "mynok";
		if ( mdl == "su.3do" ) return "sucker";
		if ( mdl == "oc.3do" ) return "octopus";
		if ( mdl == "yu.3do" ) return "yun";
		if ( mdl == "bo.3do" ) return "boc";
		if ( mdl == "ma.3do" ) return "maw";
		if ( mdl == "go.3do" ) return "gorc";
		if ( mdl == "pi.3do" ) return "pic";
		if ( mdl == "sa.3do" ) return "sariss";
		if ( mdl == "je.3do" ) return "jerec";
		if ( mdl == "gr.3do" ) return "greedo";
		if ( mdl == "ry.3do" ) return (aiFile ?? string.Empty).Contains( "pun", StringComparison.OrdinalIgnoreCase ) ? "reeyeesfist" : "reeyees";
		if ( mdl == "rh.3do" ) return "reeyeesbh";
		if ( mdl == "rystr.3do" ) return "reeyeesgun";
		if ( mdl == "rhstr.3do" ) return "reeyeesbhgun";
		if ( mdl == "tk.3do" ) return "tuskan";
		if ( mdl == "th.3do" ) return "tuskanbh";
		if ( mdl == "tkstr.3do" ) return "tuskangun";
		if ( mdl == "thstr.3do" ) return "tuskanbhgun";
		if ( mdl == "bs.3do" ) return "bossk";
		if ( mdl == "bsrld.3do" ) return "bosskrld";
		if ( mdl == "gm.3do" ) return "gammorean";

		var ai = (aiFile ?? string.Empty).ToLowerInvariant();
		if ( ai.StartsWith( "io" ) ) return "iofficer";
		if ( ai.StartsWith( "icreap" ) ) return "icommandorpt";
		if ( ai.StartsWith( "ic" ) ) return "icommando";
		if ( ai.StartsWith( "streap" ) ) return "stormtroop3";
		if ( ai.StartsWith( "strail" ) ) return "stormtroop4";
		if ( ai.StartsWith( "st" ) ) return "stormtroop";
		if ( ai.StartsWith( "gr" ) ) return "greedo";
		if ( ai.StartsWith( "bl" ) ) return "bosskrld";
		if ( ai.StartsWith( "bo" ) ) return "bossk";
		if ( ai.StartsWith( "gg" ) ) return "gammorean";
		return null;
	}
}
