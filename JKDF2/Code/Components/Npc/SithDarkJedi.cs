using System;
using System.Collections.Generic;
using SithEngine.Sith;

namespace SithEngine;

public enum SithBossForcePower
{
	None = 0,
	Persuasion,
	Blinding,
	Destruction,
	Repel,
	Throw,
	Grip,
	DeadlySight,
	Pull,
	Lightning
}

/// <summary>Retail darkjedi_*.cog saber visual &amp; Force power profile for each of the Seven Dark Jedi.</summary>
public sealed record SithDarkJediConfig(
	SithSaberColor BladeColor,
	float BladeLengthJku,
	float BaseRadiusJku,
	bool DualSabers,
	SithBossForcePower Power1,
	SithBossForcePower Power2,
	SithBossForcePower Power3,
	int DestructionLevel = 3 )
{
	public static SithDarkJediConfig Resolve( string templateName ) => (templateName ?? string.Empty).ToLowerInvariant() switch
	{
		"yun" or "yun2" => new( SithSaberColor.Yellow, 0.100f, 0.0030f, false, SithBossForcePower.Persuasion, SithBossForcePower.Blinding, SithBossForcePower.None ),
		"boc" => new( SithSaberColor.Purple, 0.110f, 0.0030f, true, SithBossForcePower.Destruction, SithBossForcePower.Repel, SithBossForcePower.None, DestructionLevel: 3 ),
		"maw" => new( SithSaberColor.DarkRed, 0.125f, 0.0045f, false, SithBossForcePower.Throw, SithBossForcePower.Grip, SithBossForcePower.None ),
		"gorc" => new( SithSaberColor.Orange, 0.185f, 0.0090f, false, SithBossForcePower.Grip, SithBossForcePower.Repel, SithBossForcePower.None ),
		"pic" => new( SithSaberColor.Orange, 0.090f, 0.0030f, false, SithBossForcePower.Persuasion, SithBossForcePower.None, SithBossForcePower.None ),
		"sariss" => new( SithSaberColor.Blue, 0.118f, 0.0030f, false, SithBossForcePower.DeadlySight, SithBossForcePower.Pull, SithBossForcePower.None ),
		"jerec" => new( SithSaberColor.Red, 0.101f, 0.0030f, false, SithBossForcePower.Lightning, SithBossForcePower.Destruction, SithBossForcePower.Pull, DestructionLevel: 4 ),
		_ => new( SithSaberColor.Red, 0.110f, 0.0032f, false, SithBossForcePower.Repel, SithBossForcePower.None, SithBossForcePower.None )
	};
}

/// <summary>
/// Manages Dark Jedi lightsaber blades (including Boc's dual sabers and Gorc's giant broadsword),
/// .KEY marker 4/5/14 active swing windows, saber-vs-saber clashes, Force Persuasion cloaking,
/// and all 9 retail Dark Jedi Force powers (darkjedi_*.cog user0:).
/// </summary>
internal sealed class SithDarkJedi
{
	private static readonly string[] SwingSounds =
	[
		"ltsaberswing01.wav", "ltsaberswing02.wav", "ltsaberswing03.wav", "ltsaberswing04.wav",
		"ltsaberswing05.wav", "ltsaberswing06.wav", "ltsaberswing07.wav", "ltsaberswing08.wav",
	];

	private static readonly string[] ClashSounds =
	[
		"ltsaberhit01.wav", "ltsaberhit02.wav", "ltsaberhit03.wav", "ltsaberhit12.wav", "ltsaberhit14.wav",
	];


	private readonly SithNpc _npc;
	private SithDarkJediConfig _config;
	private float _unitScale = 400f;

	// Visual blade roots (joint 3 = primary saber, joint 4 = Boc's secondary saber).
	private GameObject _primaryBladeRoot;
	private GameObject _secondaryBladeRoot;
	private PointLight _bladeLight;
	private SoundFile _humSound;
	private SoundHandle _humHandle;
	private float _bladeExtend;
	private bool _wasIgnited;

	// Host active saber swing window driven by .KEY markers 4 / 5 / 14.
	private bool _swingActive;
	private bool _damageWindowOpen;
	private float _swingDamage;
	private float _swingEndTime;
	private readonly HashSet<GameObject> _swingHitTargets = [];

	// Active timed Force effects (Persuasion cloak, channeled Grip / Deadly Sight).
	private float _cloakUntil;
	private SithBossForcePower _channelPower;
	private GameObject _channelTarget;
	private int _channelTicksRemaining;
	private float _channelNextTick;
	private float _channelStartHp;

	public SithDarkJediConfig Config => _config;
	public bool IsIgnited { get; private set; }
	public bool IsCloaked => _cloakUntil > Time.Now;
	public bool IsDamageWindowOpen => _swingActive && _damageWindowOpen;
	public SithBossForcePower LastExecutedPower { get; private set; }
	public int ForcePowerExecutions { get; private set; }

	public SithDarkJedi( SithNpc npc )
	{
		_npc = npc;
	}

	public void Initialize( SithMount mount, string templateName )
	{
		_unitScale = mount?.UnitScale ?? 400f;
		_config = SithDarkJediConfig.Resolve( templateName );
		_bladeExtend = 0f;
		_wasIgnited = false;
		IsIgnited = false;
		_swingActive = false;
		_damageWindowOpen = false;
		_cloakUntil = 0f;
		_channelPower = SithBossForcePower.None;
	}

	public void SetIgnited( bool ignited )
	{
		if ( IsIgnited == ignited )
			return;

		IsIgnited = ignited;
		if ( Networking.IsHost )
		{
			string sfx = _npc.ContentMount?.FindSoundUrl( ignited ? "ltsaberon01.wav" : "ltsaberoff01.wav" );
			if ( !string.IsNullOrWhiteSpace( sfx ) )
				_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 0.9f, -1f, -1f );
		}
	}

	public void UpdateHost( bool alive, float dt )
	{
		if ( !alive )
		{
			SetIgnited( false );
			CancelSwing();
			CancelChannel();
			BreakCloak();
		}
		else
		{
			UpdateCloakVisual( IsCloaked );
			TickActiveSwing();
			TickChanneledPower();
		}

		UpdateBladeVisuals( alive && IsIgnited, dt );
	}

	public void UpdateProxy( bool syncedIgnited, bool syncedCloaked, float dt )
	{
		IsIgnited = syncedIgnited;
		UpdateCloakVisual( syncedCloaked );
		UpdateBladeVisuals( syncedIgnited, dt );
	}

	public void OnDamaged( float damageTaken )
	{
		if ( IsCloaked )
			BreakCloak();

		if ( _channelPower != SithBossForcePower.None && _npc.Health < _channelStartHp - 18f )
			CancelChannel();
	}

	public void BeginSwing( string clip, float damage, float durationSec )
	{
		SetIgnited( true );
		if ( IsCloaked )
			BreakCloak();

		_swingActive = true;
		_swingDamage = MathF.Max( 12f, damage );
		_swingEndTime = Time.Now + Math.Clamp( durationSec, 0.35f, 3.2f );
		_swingHitTargets.Clear();

		// If the clip has marker 4, wait for marker 4 to open the active damage window; otherwise open immediately.
		bool hasMarker4 = _npc.Puppet.HasDelayedMarker( clip, 4 );
		_damageWindowOpen = !hasMarker4;

		_npc.TriggerNetworkedAction( clip, Math.Clamp( durationSec * 0.75f, 0.3f, 2.8f ), allowUpperOverlay: true );
		if ( !hasMarker4 )
			PlayRandomSwingSound();
	}

	public void HandleSaberMarker( int markerType )
	{
		if ( !_swingActive )
			return;

		switch ( markerType )
		{
			case 4:
				_damageWindowOpen = true;
				PlayRandomSwingSound();
				break;
			case 5:
				_damageWindowOpen = false;
				break;
			case 14:
				// Multi-swing combo separator (bochop, jeshred, macut, yuattak1): allow second strike to connect!
				_swingHitTargets.Clear();
				break;
		}
	}

	public void CancelSwing()
	{
		_swingActive = false;
		_damageWindowOpen = false;
		_swingHitTargets.Clear();
	}

	public bool ExecuteForcePower( int slot, GameObject target )
	{
		if ( !Networking.IsHost || !target.IsValid() || _config is null )
			return false;

		var power = slot switch
		{
			1 => _config.Power1,
			2 => _config.Power2,
			3 => _config.Power3,
			_ => SithBossForcePower.None
		};

		if ( power == SithBossForcePower.None )
			return false;

		LastExecutedPower = power;
		ForcePowerExecutions++;

		switch ( power )
		{
			case SithBossForcePower.Persuasion:
				CastPersuasion();
				return true;
			case SithBossForcePower.Blinding:
				CastBlinding( target );
				return true;
			case SithBossForcePower.Destruction:
				CastDestruction( target );
				return true;
			case SithBossForcePower.Repel:
				CastRepel();
				return true;
			case SithBossForcePower.Throw:
				CastThrow( target );
				return true;
			case SithBossForcePower.Grip:
				StartChannel( SithBossForcePower.Grip, target, ticks: 5, anim: "magic3" );
				return true;
			case SithBossForcePower.DeadlySight:
				StartChannel( SithBossForcePower.DeadlySight, target, ticks: 6, anim: "magic" );
				return true;
			case SithBossForcePower.Pull:
				CastPull( target );
				return true;
			case SithBossForcePower.Lightning:
				CastLightning( target );
				return true;
			default:
				return false;
		}
	}

	public void Cleanup()
	{
		SithMount.StopSoundHandle( ref _humHandle, 0.05f );
		if ( _primaryBladeRoot.IsValid() ) _primaryBladeRoot.Destroy();
		if ( _secondaryBladeRoot.IsValid() ) _secondaryBladeRoot.Destroy();
		if ( _bladeLight.IsValid() ) _bladeLight.GameObject.Destroy();
		_primaryBladeRoot = null;
		_secondaryBladeRoot = null;
		_bladeLight = null;
	}

	private void TickActiveSwing()
	{
		if ( !_swingActive )
			return;

		if ( Time.Now >= _swingEndTime )
		{
			CancelSwing();
			return;
		}

		if ( !_damageWindowOpen )
			return;

		float reach = MathF.Max( _npc.MeleeRange, (_config.BladeLengthJku + 0.14f) * _unitScale );
		var target = _npc.Brain?.CombatTarget;
		if ( !target.IsValid() || _swingHitTargets.Contains( target ) )
			return;

		var toTarget = target.WorldPosition - _npc.WorldPosition;
		if ( toTarget.Length > reach )
			return;

		var flatDir = toTarget.WithZ( 0f );
		if ( flatDir.LengthSquared > 1e-4f &&
			Vector3.Dot( _npc.WorldRotation.Forward.WithZ( 0f ).Normal, flatDir.Normal ) < 0.05f )
		{
			return;
		}

		_swingHitTargets.Add( target );
		var hitPos = SithAiBrain.GetTargetAimPoint( target );
		var hitNorm = flatDir.LengthSquared > 1e-4f ? -flatDir.Normal : -_npc.WorldRotation.Forward;

		// Check for authentic saber-vs-saber clash!
		bool clashed = false;
		if ( target.Components.GetInDescendantsOrSelf<SithLightsaber>() is { IsValid: true, IsActive: true, IsIgnited: true } )
		{
			clashed = Game.Random.Float( 0f, 1f ) < 0.35f;
		}
		else if ( target.Components.GetInAncestorsOrSelf<SithNpc>() is { IsValid: true, AiArchetype: SithAiArchetype.DarkJedi } otherDj &&
			otherDj.Brain?.IsBlockingSaber == true )
		{
			clashed = Game.Random.Float( 0f, 1f ) < 0.50f;
		}

		if ( clashed )
		{
			SpawnSaberSparks( SithSaberSparkType.Saber, hitPos, hitNorm );
			PlayRandomClashSound( hitPos );
			ApplyImpulse( target, (flatDir.LengthSquared > 1e-4f ? flatDir.Normal : _npc.WorldRotation.Forward) * 180f + Vector3.Up * 60f );
			return;
		}

		foreach ( var dmg in target.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
		{
			var info = new DamageInfo( _swingDamage, _npc.GameObject, _npc.GameObject ) { Position = hitPos };
			info.Tags.Add( "saber" );
			info.Tags.Add( "melee" );
			dmg.OnDamage( info );
		}

		SpawnSaberSparks( SithSaberSparkType.Blood, hitPos, hitNorm );
		var fleshSfx = _npc.ContentMount?.FindSoundUrl( "ltsaberhit13.wav" ) ?? _npc.ContentMount?.FindSoundUrl( "kbodyhit01.wav" );
		if ( !string.IsNullOrWhiteSpace( fleshSfx ) )
			_npc.BroadcastPlaySound( fleshSfx, hitPos, 0.9f, -1f, -1f );
	}

	private void CastPersuasion()
	{
		_cloakUntil = Time.Now + 9.0f;
		UpdateCloakVisual( true );
		var sfx = _npc.ContentMount?.FindSoundUrl( "forcepersuasion01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 0.85f, -1f, -1f );
	}

	private void BreakCloak()
	{
		_cloakUntil = 0f;
		UpdateCloakVisual( false );
	}

	private void UpdateCloakVisual( bool cloaked )
	{
		if ( !_npc.Renderer.IsValid() )
			return;

		var targetTint = cloaked ? new Color( 0.7f, 0.85f, 1f, 0.14f ) : Color.White;
		if ( _npc.Renderer.Tint != targetTint )
			_npc.Renderer.Tint = targetTint;
	}

	private void CastBlinding( GameObject target )
	{
		TriggerForceAnim( "magic" );
		var sfx = _npc.ContentMount?.FindSoundUrl( "forceblind01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 1.0f, -1f, -1f );

		var pos = SithAiBrain.GetTargetAimPoint( target );
		SpawnSaberSparks( SithSaberSparkType.Saber, pos, -_npc.WorldRotation.Forward );
		DealForceDamage( target, 8f, pos );
		ApplyImpulse( target, (target.WorldPosition - _npc.WorldPosition).WithZ( 0f ).Normal * 160f + Vector3.Up * 80f );
	}

	private void CastDestruction( GameObject target )
	{
		TriggerForceAnim( "magic2" );
		var mount = _npc.ContentMount;
		var sfx = mount?.FindSoundUrl( "forcedestruct01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 1.0f, -1f, -1f );

		var origin = _npc.EyePosition + _npc.WorldRotation.Forward * 24f;
		var dir = (SithAiBrain.GetTargetAimPoint( target ) - origin).Normal;
		var go = new GameObject( true, $"{_npc.DisplayName} Force Destruction" )
		{
			WorldPosition = origin,
			WorldRotation = Rotation.LookAt( dir, Vector3.Up )
		};

		var proj = go.AddComponent<SithProjectile>();
		proj.Velocity = dir * (7.0f * _unitScale);
		proj.Damage = 20f;
		proj.SplashDamage = _config.DestructionLevel >= 4 ? 60f : 45f;
		proj.SplashRadius = (_config.DestructionLevel >= 4 ? 2.0f : 1.5f) * _unitScale;
		proj.SplashForce = _config.DestructionLevel >= 4 ? 380f : 300f;
		proj.OwnerObject = _npc.GameObject;
		proj.Lifetime = 3.5f;
		proj.BoltColor = new Color( 0.85f, 0.35f, 1.0f );
		proj.LightRadius = 220f;
		proj.ImpactLightRadius = 340f;
		proj.ImpactSpriteName = "destruct8.spr";
		proj.ImpactLifetime = 0.9f;
		proj.ImpactBlastTime = 0.6f;
		proj.ExplosionSoundUrl = mount?.FindSoundUrl( "forcedestruct02.wav" ) ?? sfx;
		go.NetworkSpawn( true, null );
	}

	private void CastRepel()
	{
		TriggerForceAnim( "magic" );
		var origin = _npc.EyePosition;
		var sfx = _npc.ContentMount?.FindSoundUrl( "forcedestruct01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, origin, 0.95f, -1f, -1f );

		float radius = 0.65f * _unitScale;
		foreach ( var pc in _npc.Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( !pc.IsValid() ) continue;
			TryRepelTarget( pc.GameObject, origin, radius );
		}
		foreach ( var other in _npc.Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().ToArray() )
		{
			if ( !other.IsValid() || other == _npc ) continue;
			if ( _npc.GetRelationship( other.GameObject ).Disposition == Sandbox.Npcs.Disposition.Hostile )
				TryRepelTarget( other.GameObject, origin, radius );
		}
	}

	private void TryRepelTarget( GameObject target, Vector3 origin, float radius )
	{
		var delta = target.WorldPosition - origin;
		float dist = delta.Length;
		if ( dist > radius || dist < 1f )
			return;

		float falloff = 1f - dist / radius;
		DealForceDamage( target, 14f * falloff + 4f, SithAiBrain.GetTargetAimPoint( target ) );
		var push = (delta.WithZ( 0f ).Normal + Vector3.Up * 0.4f).Normal * (420f * falloff + 140f);
		ApplyImpulse( target, push );
	}

	private void CastThrow( GameObject target )
	{
		TriggerForceAnim( "magic2" );
		var mount = _npc.ContentMount;
		var sfx = mount?.FindSoundUrl( "forcethrow01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 0.95f, -1f, -1f );

		var aimPos = SithAiBrain.GetTargetAimPoint( target );
		for ( int i = -1; i <= 1; i++ )
		{
			var origin = _npc.EyePosition + _npc.WorldRotation.Right * (i * 38f) + Vector3.Up * (16f + MathF.Abs( i ) * 12f);
			var dir = (aimPos - origin).Normal;
			var go = new GameObject( true, $"{_npc.DisplayName} Thrown Debris" )
			{
				WorldPosition = origin,
				WorldRotation = Rotation.LookAt( dir, Vector3.Up )
			};

			var proj = go.AddComponent<SithProjectile>();
			proj.Velocity = dir * (2.6f * _unitScale);
			proj.Damage = 20f;
			proj.OwnerObject = _npc.GameObject;
			proj.Lifetime = 3.0f;
			proj.BoltColor = new Color( 0.7f, 0.55f, 0.4f );
			proj.LightRadius = 0f;
			proj.SpinDegreesPerSecond = 260f;
			proj.HitSoundUrl = mount?.FindSoundUrl( "rockhit01.wav" ) ?? mount?.FindSoundUrl( "shothit02.wav" );
			proj.ImpactSpriteName = "debrisx.spr";
			go.NetworkSpawn( true, null );
		}
	}

	private void CastPull( GameObject target )
	{
		TriggerForceAnim( "magic" );
		var sfx = _npc.ContentMount?.FindSoundUrl( "forcepull01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, target.WorldPosition + Vector3.Up * 36f, 1.0f, -1f, -1f );

		var pullDir = (_npc.WorldPosition - target.WorldPosition).WithZ( 0f );
		if ( pullDir.LengthSquared > 1e-4f )
			ApplyImpulse( target, (pullDir.Normal + Vector3.Up * 0.25f).Normal * 340f );

		DealForceDamage( target, 10f, SithAiBrain.GetTargetAimPoint( target ) );
	}

	private void CastLightning( GameObject target )
	{
		TriggerForceAnim( "magic2" );
		var mount = _npc.ContentMount;
		var sfx = mount?.FindSoundUrl( "forcelightnin01.wav" ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 1.0f, -1f, -1f );

		var origin = _npc.EyePosition + _npc.WorldRotation.Forward * 22f;
		var aimPos = SithAiBrain.GetTargetAimPoint( target );
		for ( int i = -1; i <= 1; i++ )
		{
			var dir = (Rotation.FromYaw( i * 4.5f ) * (aimPos - origin).Normal).Normal;
			var go = new GameObject( true, $"{_npc.DisplayName} Force Lightning" )
			{
				WorldPosition = origin,
				WorldRotation = Rotation.LookAt( dir, Vector3.Up )
			};

			var proj = go.AddComponent<SithProjectile>();
			proj.Velocity = dir * (5.5f * _unitScale);
			proj.Damage = 15f;
			proj.OwnerObject = _npc.GameObject;
			proj.Lifetime = 1.2f;
			proj.BoltColor = new Color( 0.45f, 0.85f, 1.0f );
			proj.LightRadius = 180f;
			proj.ProjectileModelUrl = mount?.FindModelUrl( "ligt2.3do" );
			proj.SpinDegreesPerSecond = 360f;
			proj.ImpactSpriteName = "conx.spr";
			proj.HitSoundUrl = sfx;
			go.NetworkSpawn( true, null );
		}
	}

	private void StartChannel( SithBossForcePower power, GameObject target, int ticks, string anim )
	{
		TriggerForceAnim( anim );
		_channelPower = power;
		_channelTarget = target;
		_channelTicksRemaining = ticks;
		_channelNextTick = Time.Now + 0.35f;
		_channelStartHp = _npc.Health;

		string sfxName = power == SithBossForcePower.DeadlySight ? "forcedsight01.wav" : "forcegrip01.wav";
		var sfx = _npc.ContentMount?.FindSoundUrl( sfxName ) ?? _npc.ForceSoundUrl;
		if ( !string.IsNullOrWhiteSpace( sfx ) )
			_npc.BroadcastPlaySound( sfx, _npc.EyePosition, 1.0f, -1f, -1f );
	}

	private void TickChanneledPower()
	{
		if ( _channelPower == SithBossForcePower.None )
			return;

		if ( _channelTicksRemaining <= 0 || !_npc.Brain.IsLiveTarget( _channelTarget ) )
		{
			CancelChannel();
			return;
		}

		if ( Time.Now < _channelNextTick )
			return;

		_channelNextTick = Time.Now + 0.5f;
		_channelTicksRemaining--;

		float maxDist = (_channelPower == SithBossForcePower.DeadlySight ? 3.5f : 2.0f) * _unitScale;
		if ( _channelTarget.WorldPosition.Distance( _npc.WorldPosition ) > maxDist )
		{
			CancelChannel();
			return;
		}

		var pos = SithAiBrain.GetTargetAimPoint( _channelTarget );
		DealForceDamage( _channelTarget, _channelPower == SithBossForcePower.DeadlySight ? 8f : 10f, pos );

		if ( _channelPower == SithBossForcePower.DeadlySight )
		{
			SpawnSaberSparks( SithSaberSparkType.Blood, pos, -_npc.WorldRotation.Forward );
		}
		else if ( _channelPower == SithBossForcePower.Grip )
		{
			// Choke animation on NPC targets + slight upward lift.
			if ( _channelTarget.Components.GetInAncestorsOrSelf<SithNpc>() is { IsValid: true } victimNpc &&
				victimNpc.Puppet?.HasSubmode( 0, "choke" ) == true )
			{
				victimNpc.TriggerNetworkedAction( "choke", 0.45f );
			}
			ApplyImpulse( _channelTarget, Vector3.Up * 65f );
		}
	}

	private void CancelChannel()
	{
		_channelPower = SithBossForcePower.None;
		_channelTarget = null;
		_channelTicksRemaining = 0;
	}

	private void TriggerForceAnim( string preferred )
	{
		string clip = _npc.Puppet.HasSubmode( _npc.Puppet.ArmedMode, preferred )
			? preferred
			: (_npc.Puppet.HasSubmode( _npc.Puppet.ArmedMode, "magic" ) ? "magic" : null);
		if ( !string.IsNullOrWhiteSpace( clip ) )
			_npc.TriggerNetworkedAction( clip, 0.55f );
	}

	private void DealForceDamage( GameObject target, float damage, Vector3 hitPos )
	{
		foreach ( var dmg in target.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
		{
			var info = new DamageInfo( damage, _npc.GameObject, _npc.GameObject ) { Position = hitPos };
			info.Tags.Add( "force" );
			dmg.OnDamage( info );
		}
	}

	private static void ApplyImpulse( GameObject target, Vector3 impulse )
	{
		if ( target.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } pc && pc.Body.IsValid() )
			pc.Body.Velocity += impulse;
		else if ( target.Components.GetInAncestorsOrSelf<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb )
			rb.Velocity += impulse;
	}

	private void SpawnSaberSparks( SithSaberSparkType type, Vector3 pos, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || _npc.Scene is null )
			return;

		var go = new GameObject( true, "DarkJediSaberSparks" ) { WorldPosition = pos };
		var fx = go.AddComponent<SithSaberSparksEffect>();
		fx.SparkType = type;
		fx.HitNormal = normal.LengthSquared > 1e-4f ? normal.Normal : Vector3.Up;
		fx.UnitScale = _unitScale;
	}

	private void PlayRandomSwingSound()
	{
		var url = _npc.ContentMount?.FindSoundUrl( SwingSounds[Game.Random.Int( 0, SwingSounds.Length - 1 )] );
		if ( !string.IsNullOrWhiteSpace( url ) )
			_npc.BroadcastPlaySound( url, _npc.EyePosition, 0.85f, -1f, -1f );
	}

	private void PlayRandomClashSound( Vector3 pos )
	{
		var url = _npc.ContentMount?.FindSoundUrl( ClashSounds[Game.Random.Int( 0, ClashSounds.Length - 1 )] );
		if ( !string.IsNullOrWhiteSpace( url ) )
			_npc.BroadcastPlaySound( url, pos, 0.95f, -1f, -1f );
	}

	private void UpdateBladeVisuals( bool ignited, float dt )
	{
		if ( Application.IsDedicatedServer || _config is null )
			return;

		float targetExt = ignited ? 1f : 0f;
		float step = dt / 0.38f;
		_bladeExtend = _bladeExtend < targetExt
			? MathF.Min( targetExt, _bladeExtend + step )
			: MathF.Max( targetExt, _bladeExtend - step );

		if ( ignited && !_wasIgnited )
		{
			_wasIgnited = true;
			_humSound ??= _npc.ContentMount?.LoadLoopingSound( "ltsaberlp01.wav" );
		}
		else if ( !ignited && _wasIgnited )
		{
			_wasIgnited = false;
			SithMount.StopSoundHandle( ref _humHandle, 0.1f );
		}

		if ( _bladeExtend <= 0.01f )
		{
			if ( _primaryBladeRoot.IsValid() ) _primaryBladeRoot.Enabled = false;
			if ( _secondaryBladeRoot.IsValid() ) _secondaryBladeRoot.Enabled = false;
			if ( _bladeLight.IsValid() ) _bladeLight.Enabled = false;
			return;
		}

		if ( _humSound is not null && ignited )
			SithMount.MaintainLoopAtPosition( ref _humHandle, _humSound, _npc.EyePosition, 0.42f );

		EnsureBladeRoot( ref _primaryBladeRoot, "DarkJediBladePrimary" );
		PositionBladeOnJoint( _primaryBladeRoot, 3 );

		if ( _config.DualSabers )
		{
			EnsureBladeRoot( ref _secondaryBladeRoot, "DarkJediBladeSecondary" );
			PositionBladeOnJoint( _secondaryBladeRoot, 4 );
		}

		if ( !_bladeLight.IsValid() )
		{
			var lgo = new GameObject( _npc.GameObject, true, "DarkJediSaberLight" );
			lgo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_bladeLight = lgo.AddComponent<PointLight>();
			_bladeLight.Shadows = false;
		}

		_bladeLight.Enabled = true;
		_bladeLight.WorldPosition = _primaryBladeRoot.IsValid()
			? _primaryBladeRoot.WorldPosition + _primaryBladeRoot.WorldRotation.Forward * (_config.BladeLengthJku * _unitScale * 0.5f)
			: _npc.EyePosition + _npc.WorldRotation.Forward * 24f;
		_bladeLight.Radius = 150f * _bladeExtend;
		_bladeLight.LightColor = GetGlowColor( _config.BladeColor ) * (1.35f * _bladeExtend);
	}

	private void PositionBladeOnJoint( GameObject bladeRoot, int pupJointType )
	{
		if ( !bladeRoot.IsValid() )
			return;

		var blade = bladeRoot.Components.Get<SithSaberBladeRenderer>( FindMode.EverythingInSelf );
		if ( !blade.IsValid() )
			return;

		if ( !_npc.Puppet.TryGetJointBoneTransform( pupJointType, out var tx ) )
		{
			blade.SetVisible( false );
			return;
		}

		bladeRoot.WorldPosition = tx.Position;
		bladeRoot.WorldRotation = tx.Rotation;
		blade.UpdateBlade( tx.Position, tx.Rotation.Forward, _bladeExtend, _config.BladeColor, 1f, visible: _bladeExtend > 0.01f );
	}

	private void EnsureBladeRoot( ref GameObject root, string name )
	{
		if ( root.IsValid() )
			return;

		float len = _config.BladeLengthJku * _unitScale;
		float baseRad = MathF.Max( 1.0f, _config.BaseRadiusJku * _unitScale );
		float tipRad = baseRad * 0.56f;

		root = new GameObject( _npc.GameObject, true, name );
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var blade = root.AddComponent<SithSaberBladeRenderer>();
		blade.BladeColor = _config.BladeColor;
		blade.BladeLength = len;
		blade.BaseRadius = baseRad;
		blade.TipRadius = tipRad;
		blade.OverlayMode = false;
		blade.SetVisible( false );
	}

	private static Color GetGlowColor( SithSaberColor color ) => color switch
	{
		SithSaberColor.Blue => new Color( 0.20f, 0.55f, 1.00f ),
		SithSaberColor.Red => new Color( 1.00f, 0.12f, 0.12f ),
		SithSaberColor.DarkRed => new Color( 0.85f, 0.06f, 0.08f ),
		SithSaberColor.Yellow => new Color( 1.00f, 0.92f, 0.18f ),
		SithSaberColor.Orange => new Color( 1.00f, 0.50f, 0.08f ),
		SithSaberColor.Purple => new Color( 0.72f, 0.22f, 1.00f ),
		_ => new Color( 0.18f, 1.00f, 0.30f ),
	};

}
