using System;
using System.Collections.Generic;

namespace SithEngine;

public enum SithSaberColor
{
	Green,
	Blue,
	Red,
	DarkRed,
	Yellow,
	Orange,
	Purple
}

public enum SithSaberSparkType
{
	Wall = 0,
	Blood = 1,
	Saber = 2
}

[Title( "Lightsaber" )]
[Category( "Sith Engine" )]
[Icon( "bolt" )]
[Library( "sith_weapon_lightsaber" )]
public sealed class SithLightsaber : SithWeapon
{
	// Retail jkPlayer.c / jkSaber.c constants:
	// len=0.12 JKU (48 units), base_rad=0.0032 JKU (1.28), tip_rad=0.0018 JKU (0.72), extendRate=0.30 JKU/s (0.40s).
	private const float BladeLengthJku = 0.12f;
	private const float BladeExtendDuration = 0.40f;
	private const float IgniteDelaySeconds = 0.45f;
	private const float ComboResetWindow = 1.0f;
	private const float WallSparkThrottleSeconds = 0.20f;
	private const float SwingTraceRadius = 12f;

	private static readonly string[] SwingSounds =
	[
		"ltsaberswing01.wav",
		"ltsaberswing02.wav",
		"ltsaberswing03.wav",
		"ltsaberswing04.wav",
		"ltsaberswing05.wav",
		"ltsaberswing06.wav",
		"ltsaberswing07.wav",
		"ltsaberswing08.wav",
	];

	private static readonly string[] WallHitSounds =
	[
		"ltsaberhit05.wav",
		"ltsaberhit06.wav",
		"ltsaberhit07.wav",
	];

	private static readonly string[] SaberClashSounds =
	[
		"ltsaberhit01.wav",
		"ltsaberhit02.wav",
		"ltsaberhit03.wav",
		"ltsaberhit12.wav",
		"ltsaberhit14.wav",
	];

	[Property] public SithSaberColor BladeColor { get; set; } = SithSaberColor.Green;

	protected override string WeaponDisplayName => "Lightsaber";
	protected override int WeaponSlot => 0;
	protected override int WeaponSlotOrder => 1;
	protected override string WeaponHoldType => WeaponHolds.MeleeTwoHanded;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override Vector3 WorldGripOffset => new( 0f, 0f, 3.5f );
	protected override Angles WorldGripAngles => new( -90f, 0f, 0f );

	protected override string ViewModel3do => "sabv.3do";
	protected override string WorldModel3do => "sabg.3do";
	protected override string PickupModel3do => "sabp.3do";

	protected override string AmmoResourcePath => null;
	protected override int WeaponStartingAmmo => 0;

	protected override float WeaponPrimaryDelay => 0.25f;
	protected override bool WeaponPrimaryAutomatic => false;
	protected override float WeaponSecondaryDelay => 2.0f;
	protected override bool WeaponSecondaryAutomatic => false;
	protected override float WeaponDeployTime => 12f / 15f;

	// Mount/dismount sounds are timed with ignition/retraction rather than base OnEquipped/OnHolstered.
	protected override string MountSoundWav => null;
	protected override string DismountSoundWav => null;
	protected override string OutSoundWav => null;


	private bool _ignited;
	private bool _pendingIgnite;
	private TimeUntil _igniteAt;
	private float _bladeExtend;

	private int _comboStep;
	private TimeSince _sinceLastSwing = 10f;
	private bool _nextBackAlt;
	private bool _nextStandAlt;
	private int _nextBlockAnim;

	// Host-authoritative active swing state.
	private bool _swingActive;
	private TimeUntil _swingWindupUntil;
	private TimeUntil _swingEndUntil;
	private float _swingDamage;
	private float _swingReachJku;
	private TimeSince _sinceWallSpark = 1f;
	private readonly HashSet<GameObject> _swingHitTargets = new();

	// Visuals & audio.
	private SoundFile _humSound;
	private SoundHandle _humHandle;
	private GameObject _viewBladeRoot;
	private GameObject _worldBladeRoot;
	private PointLight _bladeLight;

	public bool IsIgnited => _ignited && _bladeExtend > 0.35f;

	public override bool HasSecondaryAmmo() => true;

	protected override void OnEquipped()
	{
		base.OnEquipped();

		_comboStep = 0;
		_nextBackAlt = false;
		_nextStandAlt = false;
		_swingActive = false;
		_swingHitTargets.Clear();
		_bladeExtend = 0f;
		_ignited = false;
		_pendingIgnite = true;
		_igniteAt = IgniteDelaySeconds;

		EnsureWorldBlade();
		EnsureViewBlade();
	}

	protected override void OnHolstered()
	{
		ExtinguishSaber( playOffSound: _ignited || _pendingIgnite );
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		ExtinguishSaber( playOffSound: false );
		DestroyBlades();
		base.OnDestroy();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		EnsureViewBlade();
	}

	protected override void CreateWorldModel()
	{
		base.CreateWorldModel();
		EnsureWorldBlade();
	}

	protected override void DestroyWorldModel()
	{
		if ( _worldBladeRoot.IsValid() )
			_worldBladeRoot.Destroy();
		_worldBladeRoot = null;
		base.DestroyWorldModel();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( IsActive && IsHeld )
		{
			if ( _pendingIgnite && _igniteAt )
			{
				_pendingIgnite = false;
				IgniteSaber();
			}

			float targetExtend = _ignited ? 1f : 0f;
			float step = Time.Delta / BladeExtendDuration;
			if ( _bladeExtend < targetExtend )
				_bladeExtend = MathF.Min( targetExtend, _bladeExtend + step );
			else if ( _bladeExtend > targetExtend )
				_bladeExtend = MathF.Max( targetExtend, _bladeExtend - step );

			UpdateHumAudio();
		}
		else
		{
			_bladeExtend = 0f;
			StopHumAudio();
		}

		UpdateWorldBladeVisual();
		UpdateBladeLight();
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();

		if ( !Networking.IsHost || !_swingActive )
			return;

		if ( !IsActive || !IsHeld || _swingEndUntil )
		{
			_swingActive = false;
			_swingHitTargets.Clear();
			return;
		}

		if ( !_swingWindupUntil )
			return;

		RunHostSaberSweep();
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, in view );
		UpdateViewBladeVisual();
	}

	public override void PrimaryAttack()
	{
		if ( !IsHeld || !IsActive )
			return;

		if ( _pendingIgnite )
		{
			_pendingIgnite = false;
			IgniteSaber();
		}

		var move = !IsProxy ? Input.AnalogMove : Vector3.Zero;
		string clip;
		float damage;
		float reachJku;
		float cooldown;
		float activeWindow;
		string swingWav;

		if ( move.y < -0.15f )
		{
			// Right strafe slash (weap_saber.cog: SabVr1, dmg 50, len 0.15, wait 0.8)
			clip = "slash_right";
			damage = 50f;
			reachJku = 0.15f;
			cooldown = 0.8f;
			activeWindow = 0.30f;
			swingWav = SwingSounds[Game.Random.Int( 0, 6 )];
			_comboStep = 0;
		}
		else if ( move.y > 0.15f )
		{
			// Left strafe slash (weap_saber.cog: SabVl1, dmg 50, len 0.15, wait 0.8)
			clip = "slash_left";
			damage = 50f;
			reachJku = 0.15f;
			cooldown = 0.8f;
			activeWindow = 0.30f;
			swingWav = SwingSounds[Game.Random.Int( 0, 6 )];
			_comboStep = 0;
		}
		else if ( move.x < -0.15f )
		{
			// Backwards slash (weap_saber.cog: SabVb1/SabVb2, dmg 50, len 0.15, wait 0.8)
			clip = _nextBackAlt ? "slash_back2" : "slash_back1";
			_nextBackAlt = !_nextBackAlt;
			damage = 50f;
			reachJku = 0.15f;
			cooldown = 0.8f;
			activeWindow = 0.30f;
			swingWav = SwingSounds[Game.Random.Int( 0, 6 )];
			_comboStep = 0;
		}
		else if ( move.x > 0.15f )
		{
			// 3-hit quick slash combo only while moving forward (weap_saber.cog: 40 -> 40 -> 60 dmg)
			if ( _sinceLastSwing > ComboResetWindow )
				_comboStep = 0;

			if ( _comboStep == 0 )
			{
				clip = "slash_quick1";
				damage = 40f;
				reachJku = 0.15f;
				cooldown = 0.25f;
				activeWindow = 0.22f;
				swingWav = "ltsaberswing01.wav";
				_comboStep = 1;
			}
			else if ( _comboStep == 1 )
			{
				clip = "slash_quick2";
				damage = 40f;
				reachJku = 0.15f;
				cooldown = 0.25f;
				activeWindow = 0.22f;
				swingWav = "ltsaberswing03.wav";
				_comboStep = 2;
			}
			else
			{
				clip = "slash_quick1";
				damage = 60f;
				reachJku = 0.20f;
				cooldown = 1.0f;
				activeWindow = 0.28f;
				swingWav = "ltsaberswing02.wav";
				_comboStep = 0;
			}
		}
		else
		{
			// Standing / idle alternating strike (weap_saber.cog: SabVsnp1 / SabVsnp2, dmg 50, len 0.25, wait 0.8)
			clip = _nextStandAlt ? "slash_stand2" : "slash_stand1";
			_nextStandAlt = !_nextStandAlt;
			damage = 50f;
			reachJku = 0.25f;
			cooldown = 0.8f;
			activeWindow = 0.40f;
			swingWav = SwingSounds[Game.Random.Int( 0, 6 )];
			_comboStep = 0;
		}

		TriggerSwing( clip, damage, reachJku, cooldown, windup: 0.05f, activeWindow, swingWav );
	}

	public override void SecondaryAttack()
	{
		if ( !IsHeld || !IsActive )
			return;

		if ( _pendingIgnite )
		{
			_pendingIgnite = false;
			IgniteSaber();
		}

		// Heavy power chop (weap_saber.cog: SabVch, dmg 160, len 0.30, wait 2.0)
		_comboStep = 0;
		TriggerSwing(
			clip: "slash_heavy",
			damage: 160f,
			reachJku: 0.30f,
			cooldown: 2.0f,
			windup: 0.22f,
			activeWindow: 0.55f,
			swingWav: "ltsaberswingdbl01.wav" );
	}

	private void TriggerSwing( string clip, float damage, float reachJku, float cooldown, float windup, float activeWindow, string swingWav )
	{
		_sinceLastSwing = 0f;
		SetNextFire( cooldown );

		if ( !IsProxy )
		{
			NotifyFired();

			string povFallback = clip switch
			{
				"slash_stand2" => "slash_quick2",
				"slash_stand1" => "slash_quick1",
				_ => null
			};

			(ViewModel?.GetComponent<SithWeaponViewModel>())?.PlayClipWithFollowup( clip, fallbackClip: povFallback );
			OwnerCharacter?.PlaySaberSlash( clip );
		}

		StartHostSwing( damage, reachJku, windup, activeWindow, swingWav );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void StartHostSwing( float damage, float reachJku, float windup, float activeWindow, string swingWav )
	{
		if ( !IsActive )
			return;

		_swingActive = true;
		_swingDamage = Math.Clamp( damage, 10f, 200f );
		_swingReachJku = Math.Clamp( reachJku, 0.10f, 0.35f );
		_swingWindupUntil = Math.Clamp( windup, 0f, 0.5f );
		_swingEndUntil = Math.Clamp( windup + activeWindow, 0.1f, 1.2f );
		_swingHitTargets.Clear();

		var soundPos = Owner.IsValid() ? Owner.EyePosition : WorldPosition;
		BroadcastSwingSound( soundPos, swingWav );
	}

	private void RunHostSaberSweep()
	{
		if ( !Owner.IsValid() )
			return;

		float scale = ContentMount?.UnitScale ?? 400f;
		// Add small body-to-hilt offset (0.04 JKU = 16 units) to retail bladeLength (0.15..0.30 JKU).
		float reach = (_swingReachJku + 0.04f) * scale;
		var eye = Owner.EyeTransform;
		var ownerGo = Owner.GameObject;

		// Do not exclude "playercontroller" so SithNpc capsule colliders are hit.
		var hit = Scene.Trace.Ray( eye.Position, eye.Position + eye.Forward * reach )
			.Radius( SwingTraceRadius )
			.WithoutTags( "noclip" )
			.IgnoreGameObjectHierarchy( ownerGo )
			.Run();

		if ( !hit.Hit || !hit.GameObject.IsValid() )
			return;

		var targetRoot = hit.GameObject.Root ?? hit.GameObject;
		var normal = hit.Normal.LengthSquared > 1e-4f ? hit.Normal.Normal : -eye.Forward;

		var hitNpc = hit.GameObject.Components.GetInAncestorsOrSelf<SithNpc>();
		var hitPlayer = hit.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		bool isFlesh = hitNpc.IsValid() || hitPlayer.IsValid();

		if ( isFlesh )
		{
			if ( !_swingHitTargets.Add( targetRoot ) )
				return;

			bool saberClash = hitNpc.IsValid() && hitNpc.AiArchetype == SithAiArchetype.DarkJedi && Game.Random.Float( 0f, 1f ) < 0.35f;

			if ( !saberClash )
			{
				foreach ( var dmg in hit.GameObject.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
				{
					var info = new DamageInfo( _swingDamage, ownerGo, GameObject )
					{
						Position = hit.EndPosition
					};
					info.Tags.Add( "saber" );
					info.Tags.Add( "melee" );
					dmg.OnDamage( info );
				}

				if ( hitPlayer.IsValid() && hitPlayer.Body.IsValid() )
					hitPlayer.Body.Velocity += (eye.Forward + Vector3.Up * 0.2f).Normal * 140f;
			}

			BroadcastSaberHit(
				hit.EndPosition,
				normal,
				saberClash ? (int)SithSaberSparkType.Saber : (int)SithSaberSparkType.Blood );
		}
		else
		{
			if ( _swingHitTargets.Add( targetRoot ) )
			{
				foreach ( var dmg in hit.GameObject.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
				{
					var info = new DamageInfo( _swingDamage, ownerGo, GameObject )
					{
						Position = hit.EndPosition
					};
					info.Tags.Add( "saber" );
					info.Tags.Add( "melee" );
					dmg.OnDamage( info );
				}

				if ( hit.GameObject.Components.GetInAncestorsOrSelf<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb )
					rb.Velocity += (eye.Forward + Vector3.Up * 0.2f).Normal * 140f;
			}

			if ( _sinceWallSpark >= WallSparkThrottleSeconds )
			{
				_sinceWallSpark = 0f;
				BroadcastSaberHit( hit.EndPosition, normal, (int)SithSaberSparkType.Wall );
			}
		}
	}

	/// <summary>
	/// Returns true when the saber is ignited, idle (autoblock active per weap_saber.cog 0x2000),
	/// and facing an incoming projectile.
	/// </summary>
	internal bool CanDeflectProjectile( Vector3 incomingVelocity )
	{
		if ( !IsActive || !IsHeld || !IsIgnited || _swingActive || !Owner.IsValid() )
			return false;

		if ( incomingVelocity.LengthSquared <= 1e-4f )
			return false;

		// Incoming bolt must travel roughly toward the player's front arc.
		float dot = Owner.EyeTransform.Forward.Dot( -incomingVelocity.Normal );
		return dot >= 0.35f;
	}

	internal void OnDeflectedProjectile( Vector3 hitPos, Vector3 normal )
	{
		BroadcastDeflectFeedback( hitPos, normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastDeflectFeedback( Vector3 hitPos, Vector3 normal )
	{
		if ( Application.IsDedicatedServer )
			return;

		PlayMountSound( SaberClashSounds[Game.Random.Int( 0, SaberClashSounds.Length - 1 )], hitPos );
		SpawnSparks( hitPos, normal, SithSaberSparkType.Saber );

		if ( !IsProxy )
		{
			int blockIdx = _nextBlockAnim;
			string blockClip = blockIdx switch
			{
				0 => "block0",
				1 => "block1",
				_ => "block2"
			};
			_nextBlockAnim = (_nextBlockAnim + 1) % 3;
			(ViewModel?.GetComponent<SithWeaponViewModel>())?.PlayClipWithFollowup( blockClip );
			OwnerCharacter?.PlaySaberBlock( blockIdx );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastSwingSound( Vector3 pos, string wavName )
	{
		if ( Application.IsDedicatedServer )
			return;

		PlayOwnerSound( wavName, 1f, 200f, 1000f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastSaberHit( Vector3 hitPos, Vector3 hitNormal, int sparkTypeInt )
	{
		if ( Application.IsDedicatedServer )
			return;

		var sparkType = (SithSaberSparkType)sparkTypeInt;
		string wav = sparkType switch
		{
			SithSaberSparkType.Blood => "ltsaberbodyhit01.wav",
			SithSaberSparkType.Saber => SaberClashSounds[Game.Random.Int( 0, 1 )],
			_ => WallHitSounds[Game.Random.Int( 0, WallHitSounds.Length - 1 )]
		};

		PlayMountSound( wav, hitPos );
		SpawnSparks( hitPos, hitNormal, sparkType );
	}

	private void SpawnSparks( Vector3 pos, Vector3 normal, SithSaberSparkType sparkType )
	{
		if ( Scene is null )
			return;

		var n = normal.LengthSquared > 1e-4f ? normal.Normal : Vector3.Up;
		var go = new GameObject( true, "SithSaberSparks" )
		{
			WorldPosition = pos + n * 2f
		};
		var fx = go.AddComponent<SithSaberSparksEffect>();
		fx.SparkType = sparkType;
		fx.HitNormal = n;
		fx.UnitScale = ContentMount?.UnitScale ?? 400f;
	}

	private void IgniteSaber()
	{
		if ( _ignited )
			return;

		_ignited = true;

		if ( !Application.IsDedicatedServer )
			PlayOwnerSound( "ltsaberon01.wav" );
	}

	private void ExtinguishSaber( bool playOffSound )
	{
		_pendingIgnite = false;
		_ignited = false;
		_swingActive = false;
		_swingHitTargets.Clear();
		_bladeExtend = 0f;

		StopHumAudio();

		if ( playOffSound && !Application.IsDedicatedServer && Owner.IsValid() )
			PlayOwnerSound( "ltsaberoff01.wav" );
	}

	private void UpdateHumAudio()
	{
		if ( Application.IsDedicatedServer || !_ignited )
		{
			StopHumAudio();
			return;
		}

		_humSound ??= ContentMount?.LoadLoopingSound( "ltsaberlp01.wav" );
		if ( _humSound is not null )
			MaintainOwnerLoop( ref _humHandle, _humSound, 0.55f, 200f, 1000f );
	}

	private void StopHumAudio()
	{
		SithMount.StopSoundHandle( ref _humHandle );
	}

	private void EnsureViewBlade()
	{
		if ( _viewBladeRoot.IsValid() || !ViewModel.IsValid() || IsProxy )
			return;

		_viewBladeRoot = BuildBladeObject( ViewModel, overlay: true, "SithSaberViewBlade" );
	}

	private void EnsureWorldBlade()
	{
		if ( _worldBladeRoot.IsValid() || !WorldModel.IsValid() )
			return;

		_worldBladeRoot = BuildBladeObject( WorldModel, overlay: false, "SithSaberWorldBlade" );
		_worldBladeRoot.LocalPosition = Vector3.Zero;
		_worldBladeRoot.LocalRotation = Rotation.Identity;
	}

	private GameObject BuildBladeObject( GameObject parent, bool overlay, string name )
	{
		var root = new GameObject( parent, true, name );
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		if ( overlay )
			root.Tags.Add( "firstperson", "viewmodel" );

		var blade = root.AddComponent<SithSaberBladeRenderer>();
		blade.BladeColor = BladeColor;
		blade.BladeLength = 0.12f * (ContentMount?.UnitScale ?? 400f);
		blade.BaseRadius = 0.0032f * (ContentMount?.UnitScale ?? 400f);
		blade.TipRadius = 0.0018f * (ContentMount?.UnitScale ?? 400f);
		blade.OverlayMode = overlay;
		blade.SetVisible( false );
		return root;
	}

	private void UpdateViewBladeVisual()
	{
		if ( !ViewModel.IsValid() )
			return;

		if ( !_viewBladeRoot.IsValid() )
			EnsureViewBlade();

		if ( !_viewBladeRoot.IsValid() )
			return;

		var blade = _viewBladeRoot.Components.Get<SithSaberBladeRenderer>( FindMode.EverythingInSelf );
		if ( !blade.IsValid() )
			return;

		bool visible = _bladeExtend > 0.01f && IsActive && IsHeld;
		var vmRenderer = ViewModel.GetComponent<SkinnedModelRenderer>();
		if ( visible && vmRenderer.IsValid() && vmRenderer.TryGetBoneTransform( "K_Rhand", out var handTx ) )
		{
			float stretch = ViewModel.WorldScale.y;
			blade.UpdateBlade( handTx.Position, handTx.Rotation.Forward, _bladeExtend, BladeColor, stretch, visible: true );
		}
		else
		{
			blade.SetVisible( false );
		}
	}

	private void UpdateWorldBladeVisual()
	{
		if ( !WorldModel.IsValid() )
			return;

		if ( !_worldBladeRoot.IsValid() )
			EnsureWorldBlade();

		if ( !_worldBladeRoot.IsValid() )
			return;

		var blade = _worldBladeRoot.Components.Get<SithSaberBladeRenderer>( FindMode.EverythingInSelf );
		if ( !blade.IsValid() )
			return;

		bool visible = _bladeExtend > 0.01f && IsActive && IsHeld;
		blade.UpdateBlade( WorldModel.WorldPosition, WorldModel.WorldRotation.Forward, _bladeExtend, BladeColor, 1f, visible );
	}

	private void UpdateBladeLight()
	{
		if ( Application.IsDedicatedServer )
			return;

		bool showLight = _bladeExtend > 0.05f && IsActive && IsHeld && Owner.IsValid();
		if ( !showLight )
		{
			if ( _bladeLight.IsValid() )
				_bladeLight.Enabled = false;
			return;
		}

		if ( !_bladeLight.IsValid() )
		{
			var lightGo = new GameObject( GameObject, true, "SithSaberLight" );
			lightGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_bladeLight = lightGo.AddComponent<PointLight>();
			_bladeLight.Shadows = false;
		}

		_bladeLight.Enabled = true;
		_bladeLight.WorldPosition = (Owner.ThirdPerson && _worldBladeRoot.IsValid())
			? _worldBladeRoot.WorldPosition + _worldBladeRoot.WorldRotation.Forward * 24f
			: Owner.EyePosition + Owner.EyeTransform.Forward * 28f;
		_bladeLight.Radius = 150f * _bladeExtend;
		_bladeLight.LightColor = GetBladeGlowColor( BladeColor ) * (1.35f * _bladeExtend);
	}

	private void DestroyBlades()
	{
		if ( _viewBladeRoot.IsValid() )
			_viewBladeRoot.Destroy();
		_viewBladeRoot = null;

		if ( _worldBladeRoot.IsValid() )
			_worldBladeRoot.Destroy();
		_worldBladeRoot = null;

		if ( _bladeLight.IsValid() )
			_bladeLight.GameObject.Destroy();
		_bladeLight = null;
	}

	private static Color GetBladeGlowColor( SithSaberColor color ) => color switch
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

/// <summary>
/// Replicates JKDF2 lightsaber impact sparks (+sspks_wall, +sspks_blood, +sspks_saber).
/// </summary>
[Hide]
[Library( "sith_saber_sparks_effect" )]
public sealed class SithSaberSparksEffect : Component
{
	[Property] public SithSaberSparkType SparkType { get; set; } = SithSaberSparkType.Wall;
	[Property] public Vector3 HitNormal { get; set; } = Vector3.Up;
	[Property] public float UnitScale { get; set; } = 400f;

	private static Sprite _dotSprite;

	// Wall sparks (+sspks_wall / 00ramp1.mat): bright yellow-orange sparks.
	private static readonly Color[] WallColors =
	[
		new( 1.00f, 0.96f, 0.72f ),
		new( 1.00f, 0.80f, 0.28f ),
		new( 1.00f, 0.56f, 0.14f ),
		new( 0.95f, 0.36f, 0.08f ),
	];

	// Flesh sparks (+sspks_blood / 00ramp2.mat): crimson/orange sear sparks.
	private static readonly Color[] BloodColors =
	[
		new( 1.00f, 0.35f, 0.20f ),
		new( 0.90f, 0.16f, 0.12f ),
		new( 0.72f, 0.08f, 0.08f ),
		new( 1.00f, 0.65f, 0.25f ),
	];

	// Saber clash sparks (+sspks_saber / 00teleport.mat): brilliant white-cyan plasma burst.
	private static readonly Color[] SaberColors =
	[
		new( 1.00f, 1.00f, 1.00f ),
		new( 0.82f, 0.96f, 1.00f ),
		new( 0.52f, 0.85f, 1.00f ),
		new( 0.95f, 0.98f, 0.75f ),
	];

	private ParticleEffect _effect;
	private PointLight _flash;
	private float _age;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Scene is null )
			return;

		var dotSprite = GetOrCreateDotSprite();
		if ( dotSprite is null )
			return;

		_effect = GameObject.AddComponent<ParticleEffect>();
		_effect.MaxParticles = 64;
		_effect.ApplyShape = false;
		_effect.ApplyColor = false;
		_effect.ApplyAlpha = false;
		_effect.ApplyRotation = false;
		_effect.Force = true;
		_effect.ForceDirection = new Vector3( 0f, 0f, -380f );
		_effect.Damping = 1.4f;

		var renderer = GameObject.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = dotSprite;
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.Additive = true;
		renderer.Scale = 1f;
		renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;

		float scale = UnitScale > 0f ? UnitScale : 400f;
		var normal = HitNormal.LengthSquared > 1e-4f ? HitNormal.Normal : Vector3.Up;

		int count = SparkType switch
		{
			SithSaberSparkType.Blood => 24,
			SithSaberSparkType.Saber => 32,
			_ => 36
		};

		float dotSize = (SparkType == SithSaberSparkType.Blood ? 0.005f : 0.004f) * scale;
		float lifeBase = SparkType switch
		{
			SithSaberSparkType.Saber => 0.25f,
			SithSaberSparkType.Blood => 0.18f,
			_ => 0.14f
		};

		var palette = SparkType switch
		{
			SithSaberSparkType.Blood => BloodColors,
			SithSaberSparkType.Saber => SaberColors,
			_ => WallColors
		};

		for ( int i = 0; i < count; i++ )
		{
			var dir = (normal * 0.7f + Vector3.Random).Normal;
			var p = _effect.Emit( WorldPosition + dir * Game.Random.Float( 0.5f, 3.0f ), 0f );
			p.Velocity = dir * Game.Random.Float( 65f, 185f ) + Vector3.Up * Game.Random.Float( 15f, 55f );
			p.Size = new Vector3( dotSize );
			p.Color = palette[Game.Random.Int( 0, palette.Length - 1 )];
			p.Alpha = 1f;
			p.DeathTime = p.BornTime + lifeBase + Game.Random.Float( 0f, 0.16f );
		}

		_flash = GameObject.AddComponent<PointLight>();
		_flash.Shadows = false;
		_flash.Radius = SparkType == SithSaberSparkType.Saber ? 130f : 90f;
		_flash.LightColor = palette[0] * 2.2f;
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		if ( _flash.IsValid() )
		{
			float t = Math.Clamp( _age / 0.12f, 0f, 1f );
			_flash.Enabled = t < 1f;
			_flash.Radius = float.Lerp( 110f, 20f, t );
		}

		if ( _age >= 0.45f || (_age > 0.12f && (_effect is null || !_effect.IsValid() || _effect.Particles.Count == 0)) )
		{
			GameObject.Destroy();
		}
	}

	private static Sprite GetOrCreateDotSprite()
	{
		if ( _dotSprite is not null )
			return _dotSprite;

		const int size = 8;
		var pixels = new byte[size * size * 4];
		const float center = (size - 1) * 0.5f;
		const float radius = 3.5f;

		for ( int y = 0; y < size; y++ )
		{
			for ( int x = 0; x < size; x++ )
			{
				float dx = x - center;
				float dy = y - center;
				float dist = MathF.Sqrt( dx * dx + dy * dy );
				byte alpha = dist <= radius ? (byte)255 : (byte)0;

				int idx = (y * size + x) * 4;
				pixels[idx] = 255;
				pixels[idx + 1] = 255;
				pixels[idx + 2] = 255;
				pixels[idx + 3] = alpha;
			}
		}

		var tex = Texture.Create( size, size, ImageFormat.RGBA8888 )
			.WithName( "sith_saber_spark_dot" )
			.WithData( pixels )
			.WithStaticUsage()
			.Finish();

		var sprite = new Sprite();
		sprite.Animations.Clear();
		sprite.Animations.Add( new Sprite.Animation
		{
			Name = "default",
			FrameRate = 0f,
			LoopMode = Sprite.LoopMode.None,
			Origin = new Vector2( 0.5f, 0.5f ),
			Frames = new List<Sprite.Frame> { new() { Texture = tex } }
		} );

		return _dotSprite = sprite;
	}
}
