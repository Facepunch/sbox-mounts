using System;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>
/// Handles retail-accurate NPC projectile firing, target leading, JKDF2 probabilistic accuracy,
/// ballistic lobbing, melee attacks, usable weapon drops, and limb dismemberment.
/// </summary>
internal sealed class SithNpcWeaponry
{
	private readonly SithNpc _npc;
	private SithActorTemplate _actorTemplate;
	private SithWeaponTemplate _primaryWeapon;
	private SithWeaponTemplate _secondaryWeapon;
	private SithActorProfile _profile = new();
	private float _unitScale = 400f;

	// Pending delayed fire state (triggered when .KEY marker 3 fires).
	private bool _hasPendingDelayedShot;
	private Vector3 _pendingTargetPos;
	private Vector3 _pendingTargetVel;
	private float _pendingError;
	private bool _pendingAltFire;
	private bool _pendingLead;
	private bool _pendingLob;
	private bool _pendingBypassAccuracy;

	public SithWeaponTemplate PrimaryWeapon => _primaryWeapon;
	public SithWeaponTemplate SecondaryWeapon => _secondaryWeapon;
	public SithActorProfile Profile => _profile;
	public bool HasWeapon => _primaryWeapon is not null || _secondaryWeapon is not null;

	public SithNpcWeaponry( SithNpc npc )
	{
		_npc = npc;
	}

	public void Initialize( SithMount mount, SithActorTemplate actorTemplate, SithActorProfile profileOverride = null )
	{
		_actorTemplate = actorTemplate;
		_unitScale = mount?.UnitScale ?? 400f;
		_profile = profileOverride ?? SithActorProfile.Resolve( actorTemplate?.Cog, actorTemplate?.Name );

		_primaryWeapon = null;
		_secondaryWeapon = null;
		if ( mount?.Templates is { } cat && actorTemplate is not null )
		{
			if ( !string.IsNullOrWhiteSpace( actorTemplate.Weapon ) )
				cat.TryGetWeapon( actorTemplate.Weapon, out _primaryWeapon );
			if ( !string.IsNullOrWhiteSpace( actorTemplate.Weapon2 ) )
				cat.TryGetWeapon( actorTemplate.Weapon2, out _secondaryWeapon );
		}

		_hasPendingDelayedShot = false;
	}

	public void CancelPendingShot() => _hasPendingDelayedShot = false;

	public void HandleFireMarker()
	{
		if ( !_hasPendingDelayedShot )
			return;

		_hasPendingDelayedShot = false;
		var targetPos = _pendingTargetPos;
		var targetVel = _pendingTargetVel;
		if ( !_pendingBypassAccuracy && _npc.Brain?.IsLiveTarget( _npc.Brain.CombatTarget ) == true )
		{
			targetPos = SithAiBrain.GetTargetAimPoint( _npc.Brain.CombatTarget );
			targetVel = SithAiBrain.GetTargetVelocity( _npc.Brain.CombatTarget );
		}

		ExecuteFireNow(
			targetPos,
			targetVel,
			_pendingError,
			_pendingAltFire,
			_pendingLead,
			_pendingLob,
			_pendingBypassAccuracy );
	}

	/// <summary>
	/// Fires primary or secondary weapon at targetPos with OpenJKDF2 target leading, ballistic lobbing,
	/// accuracy roll, and .KEY marker-3 delayed-fire support.
	/// </summary>
	public bool FireAtPosition(
		Vector3 targetPos,
		Vector3 targetVel,
		float error,
		bool altFire,
		bool leadTarget,
		bool lobBallistic,
		bool bypassAccuracy = false )
	{
		var weap = altFire ? (_secondaryWeapon ?? _primaryWeapon) : _primaryWeapon;
		if ( weap is null && _npc.AiArchetype != SithAiArchetype.Ranged )
			return false;

		string fireAnim = altFire && _npc.Puppet.HasSubmode( _npc.Puppet.ArmedMode, "fire2" ) ? "fire2" : "fire";
		bool delayFire = _actorTemplate?.DelayFire == true && _npc.Puppet.HasDelayedMarker( fireAnim, 3 );

		if ( delayFire && !bypassAccuracy )
		{
			_hasPendingDelayedShot = true;
			_pendingTargetPos = targetPos;
			_pendingTargetVel = targetVel;
			_pendingError = error;
			_pendingAltFire = altFire;
			_pendingLead = leadTarget;
			_pendingLob = lobBallistic;
			_pendingBypassAccuracy = bypassAccuracy;
			_npc.TriggerNetworkedAction( fireAnim, 0.25f );
			return true;
		}

		_npc.TriggerNetworkedAction( fireAnim, 0.25f );
		ExecuteFireNow( targetPos, targetVel, error, altFire, leadTarget, lobBallistic, bypassAccuracy );
		return true;
	}

	/// <summary>Fires directly along a world direction (used by TurretFire along the slewed barrel axis).</summary>
	public bool FireInDirection( Vector3 worldDir, float error = 0f, bool altFire = false )
	{
		var weap = altFire ? (_secondaryWeapon ?? _primaryWeapon) : _primaryWeapon;
		if ( weap is null )
			return false;

		var dir = worldDir.LengthSquared > 1e-4f ? worldDir.Normal : _npc.WorldRotation.Forward;
		if ( error > 0f )
		{
			dir = (dir + new Vector3(
				(Game.Random.Float( 0f, 1f ) - 0.5f) * error,
				(Game.Random.Float( 0f, 1f ) - 0.5f) * error,
				(Game.Random.Float( 0f, 1f ) - 0.5f) * error * 0.65f )).Normal;
		}

		var muzzle = ComputeMuzzlePosition();
		float speedJku = weap.SpeedJku > 0.1f ? weap.SpeedJku : (_npc.ProjectileSpeed / MathF.Max( 1f, _unitScale ));
		SpawnProjectile( weap, muzzle, dir, speedJku * _unitScale );
		_npc.Audio.PlayWeaponFire( altFire, muzzle );
		SithAwarenessSystem.Emit( _npc.Scene, SithAwarenessChannel.CombatDanger, muzzle, _npc.GameObject, 4.0f, _npc.GameObject, 1.4f, Sandbox.Npcs.StimulusKinds.Gunshot );
		return true;
	}

	/// <summary>Detonates retail SITH_AF_EXPLODE_WHEN_KILLED (+turret_exp, +probedroid_exp, +atst_exp, +remote_exp, +sentry_exp).</summary>
	public void SpawnDeathExplosion( Vector3 origin )
	{
		if ( !Networking.IsHost || _npc.Scene is null )
			return;

		var mount = _npc.ContentMount;
		string expName = !string.IsNullOrWhiteSpace( _actorTemplate?.Explode )
			? _actorTemplate.Explode
			: _profile.ExplodeTemplateOverride;

		string spr = "detx.spr";
		float life = 0.8f;
		float blastTime = 0.7f;
		float splashDmg = 10f;
		float splashRad = 180f;
		float splashForce = 160f;
		string expSndUrl = mount?.FindSoundUrl( "probeexplode01.wav" ) ?? mount?.FindSoundUrl( "expl_07.wav" );

		if ( mount?.Templates is { } cat && !string.IsNullOrWhiteSpace( expName ) &&
			cat.TryGetExplosion( expName, out var exp ) )
		{
			if ( !string.IsNullOrWhiteSpace( exp.Sprite ) ) spr = exp.Sprite;
			if ( exp.Timer > 0.05f ) life = exp.Timer;
			if ( exp.BlastTime > 0.05f ) blastTime = exp.BlastTime;
			splashDmg = exp.Damage;
			splashRad = exp.RangeJku > 0.05f ? exp.RangeJku * _unitScale : 180f;
			splashForce = exp.Force > 0f ? exp.Force * 2.5f : 120f;

			if ( !string.IsNullOrWhiteSpace( exp.SoundClass ) && mount.FindSoundClass( exp.SoundClass ) is { } snd )
			{
				var create = snd.GetAll( "create" );
				if ( create.Count > 0 && mount.FindSoundUrl( create[0].WavFile ) is { } url )
					expSndUrl = url;
			}
		}

		SithAwarenessSystem.Emit( _npc.Scene, SithAwarenessChannel.CombatDanger, origin, _npc.GameObject, 4.5f, _npc.GameObject, 1.8f, Sandbox.Npcs.StimulusKinds.Gunshot );

		if ( !string.IsNullOrWhiteSpace( expSndUrl ) )
			_npc.BroadcastPlaySound( expSndUrl, origin, 1.0f, -1f, -1f );

		if ( !Application.IsDedicatedServer && mount is not null )
			SithSpriteEffect.Spawn( _npc.Scene, mount, spr, origin, Vector3.Up, life, new Color( 1f, 0.65f, 0.2f ), 280f, blastTime );

		if ( splashDmg > 0.5f && splashRad > 16f )
		{
			foreach ( var target in _npc.Scene.GetAllComponents<Component.IDamageable>().ToArray() )
			{
				if ( target is not Component comp || !comp.IsValid() || comp.GameObject == _npc.GameObject )
					continue;

				float dist = comp.WorldPosition.Distance( origin );
				if ( dist > splashRad )
					continue;

				float dealt = splashDmg * (1f - dist / splashRad);
				if ( dealt <= 0.5f )
					continue;

				var info = new DamageInfo( dealt, _npc.GameObject, _npc.GameObject ) { Position = comp.WorldPosition };
				info.Tags.Add( "blast" );
				info.Tags.Add( "explosion" );
				target.OnDamage( info );
			}
		}

		if ( splashForce > 0f && splashRad > 16f )
		{
			foreach ( var pc in _npc.Scene.GetAllComponents<PlayerController>().ToArray() )
			{
				if ( !pc.IsValid() || !pc.Body.IsValid() ) continue;
				var delta = pc.WorldPosition + Vector3.Up * 32f - origin;
				float dist = delta.Length;
				if ( dist > splashRad || dist < 1e-2f ) continue;
				pc.Body.Velocity += (delta / dist + Vector3.Up * 0.35f).Normal * (splashForce * (1f - dist / splashRad));
			}
		}
	}

	private void ExecuteFireNow(
		Vector3 targetPos,
		Vector3 targetVel,
		float error,
		bool altFire,
		bool leadTarget,
		bool lobBallistic,
		bool bypassAccuracy )
	{
		var weap = altFire ? (_secondaryWeapon ?? _primaryWeapon) : _primaryWeapon;
		var muzzle = ComputeMuzzlePosition();

		if ( weap is { IsMelee: true } )
		{
			ExecuteMeleeStrike( weap, targetPos );
			return;
		}

		float speedJku = weap is not null && weap.SpeedJku > 0.1f
			? weap.SpeedJku
			: (_npc.ProjectileSpeed / MathF.Max( 1f, _unitScale ));
		float speedUnits = speedJku * _unitScale;

		var toTarget = targetPos - muzzle;
		float dist = toTarget.Length;
		var dir = dist > 1e-3f ? toTarget / dist : _npc.WorldRotation.Forward;

		// OpenJKDF2 sithAI_FireWeapon target leading (a7 & 1).
		if ( leadTarget && targetVel.LengthSquared > 16f && speedUnits > 100f )
		{
			var leadVec = dir * speedUnits + targetVel;
			if ( leadVec.LengthSquared > 1e-4f )
			{
				var leadDir = leadVec.Normal;
				if ( Vector3.Dot( leadDir, dir ) > 0.5f )
					dir = leadDir;
			}
		}

		// OpenJKDF2 sithAI_FireWeapon ballistic lobbing (a7 & 2 or inherently lobbed grenade templates).
		bool useLob = lobBallistic || weap is { IsLobbed: true };
		float velScale = 1f;
		if ( useLob && speedUnits > 100f )
		{
			float gravity = MathF.Abs( _npc.Scene?.PhysicsWorld?.Gravity.z ?? 800f );
			float tHalf = (dist / speedUnits) * 0.5f;
			var arcVec = dir * speedUnits + Vector3.Up * (tHalf * gravity);
			float arcSpeed = arcVec.Length;
			if ( arcSpeed > 1e-3f )
			{
				dir = arcVec / arcSpeed;
				velScale = Math.Clamp( arcSpeed / speedUnits, 0.6f, 2.2f );
			}
		}

		// OpenJKDF2 sithAI_FireWeapon probabilistic accuracy:
		// _frand() <= accuracy fires a pinpoint shot; otherwise adds random error vector.
		if ( error > 0f && (bypassAccuracy || Game.Random.Float( 0f, 1f ) > _npc.EffectiveAccuracy) )
		{
			dir = (dir + new Vector3(
				(Game.Random.Float( 0f, 1f ) - 0.5f) * error,
				(Game.Random.Float( 0f, 1f ) - 0.5f) * error,
				(Game.Random.Float( 0f, 1f ) - 0.5f) * error * 0.65f )).Normal;
		}

		if ( useLob && weap is { IsLobbed: true } )
		{
			SpawnLobbedGrenade( weap, muzzle, dir * (speedUnits * velScale) );
		}
		else
		{
			SpawnProjectile( weap, muzzle, dir, speedUnits * velScale );
		}

		_npc.Audio.PlayWeaponFire( altFire, muzzle );
		SithAwarenessSystem.Emit( _npc.Scene, SithAwarenessChannel.CombatDanger, muzzle, _npc.GameObject, 4.0f, _npc.GameObject, 1.4f, Sandbox.Npcs.StimulusKinds.Gunshot );
	}

	private void SpawnProjectile( SithWeaponTemplate weap, Vector3 muzzle, Vector3 dir, float speedUnits )
	{
		// Retail Tusken charged Bowcaster spreads: +ebowplusm (3-bolt fan), +ebowplus (5-bolt fan).
		var weapName = weap?.Name ?? string.Empty;
		if ( weapName.Equals( "+ebowplusm", StringComparison.OrdinalIgnoreCase ) )
		{
			SpawnSingleProjectile( weap, muzzle, dir, speedUnits );
			SpawnSingleProjectile( weap, muzzle, (Rotation.FromYaw( 7.1f ) * dir).Normal, speedUnits );
			SpawnSingleProjectile( weap, muzzle, (Rotation.FromYaw( -7.1f ) * dir).Normal, speedUnits );
			return;
		}
		if ( weapName.Equals( "+ebowplus", StringComparison.OrdinalIgnoreCase ) )
		{
			SpawnSingleProjectile( weap, muzzle, dir, speedUnits );
			SpawnSingleProjectile( weap, muzzle, (Rotation.FromYaw( 7.1f ) * dir).Normal, speedUnits );
			SpawnSingleProjectile( weap, muzzle, (Rotation.FromYaw( -7.1f ) * dir).Normal, speedUnits );
			SpawnSingleProjectile( weap, muzzle, (Rotation.FromYaw( 14.0f ) * dir).Normal, speedUnits );
			SpawnSingleProjectile( weap, muzzle, (Rotation.FromYaw( -14.0f ) * dir).Normal, speedUnits );
			return;
		}

		SpawnSingleProjectile( weap, muzzle, dir, speedUnits );
	}

	private void SpawnSingleProjectile( SithWeaponTemplate weap, Vector3 muzzle, Vector3 dir, float speedUnits )
	{
		var mount = _npc.ContentMount;
		var projGo = new GameObject( true, $"{_npc.DisplayName} Bolt" )
		{
			WorldPosition = muzzle,
			WorldRotation = Rotation.LookAt( dir, Vector3.Up )
		};

		var bolt = projGo.AddComponent<SithProjectile>();
		bolt.Velocity = dir * speedUnits;
		bolt.Damage = weap?.Damage > 0f ? weap.Damage : _npc.AttackDamage;
		bolt.MinDamage = weap?.MinDamage ?? 0f;
		bolt.DamageDecayRate = weap?.DamageDecayRate ?? 0f;
		bolt.OwnerObject = _npc.GameObject;
		bolt.Lifetime = Math.Clamp( weap?.Timer ?? 4f, 1.5f, 8f );
		bolt.BoltColor = ResolveBoltColor( weap );

		if ( mount is not null )
		{
			string model3do = !string.IsNullOrWhiteSpace( weap?.Model3do ) ? weap.Model3do : "str0.3do";
			bolt.ProjectileModelUrl = mount.FindModelUrl( model3do );
			ResolveImpactMetadata( mount, weap, out string spr, out float life, out float blastTime, out string hitSnd, out string fleshSnd, out float splashDmg, out float splashRad, out float splashForce );
			bolt.ImpactSpriteName = spr;
			bolt.ImpactLifetime = life;
			bolt.ImpactBlastTime = blastTime;
			bolt.HitSoundUrl = hitSnd;
			bolt.FleshHitSoundUrl = fleshSnd;
			bolt.SplashDamage = splashDmg;
			bolt.SplashRadius = splashRad;
			bolt.SplashForce = splashForce;

			// Retail SITH_WF_IMPACTSOUND (0x400) — deflectable by mag-sealed surfaces / glass / force fields.
			if ( weap is not null && (weap.TypeFlags & 0x400u) != 0u )
			{
				bolt.DeflectableByMagSeal = true;
				bolt.RicochetSoundUrl = mount.FindSoundUrl( "ricochet01.wav" ) ?? hitSnd;
			}

			// Retail SITH_WF_SURFACERICOCHET (0x4000) — Bowcaster bolts ricochet up to 2 times off walls.
			if ( weap is not null && (weap.TypeFlags & 0x4000u) != 0u )
			{
				bolt.MaxRicochets = 2;
				bolt.SpinDegreesPerSecond = 120f;
				bolt.RicochetSoundUrl = mount.FindSoundUrl( "ricochet01.wav" ) ?? hitSnd;
			}

			// Retail Bossk Concussion Rifle (+econcbullet): wide cyan shockwave blast (+econc_exp).
			// Note: +turretlaser* reuses con0.3do visually WITHOUT splash, so check weapon template name rather than model3do!
			if ( weap is not null && weap.Name.Contains( "conc", StringComparison.OrdinalIgnoreCase ) )
			{
				bolt.ImpactLightRadius = 320f;
				bolt.ExplosionSoundUrl = hitSnd ?? mount.FindSoundUrl( "concuss5.wav" );
				if ( bolt.SplashDamage <= 0f )
					bolt.SplashDamage = 60f;
				if ( bolt.SplashRadius <= 0f )
					bolt.SplashRadius = 0.8f * _unitScale;
				if ( bolt.SplashForce <= 0f )
					bolt.SplashForce = 320f;
			}

			// Retail +eraildet / +raildet2 sticky rail charges (typeflags 0x80 = SITH_WF_ATTACHFACE, 0x1 = SITH_WF_THINGHITEXPLODE).
			bool isStickyRail = model3do.Contains( "rld0", StringComparison.OrdinalIgnoreCase ) ||
				(weap is not null && (weap.TypeFlags & 0x80u) != 0u);
			if ( isStickyRail )
			{
				bolt.StickyOnHit = true;
				bolt.ExplodeOnFleshHit = weap is null || (weap.TypeFlags & 0x1u) != 0u;
				bolt.DetonateOnExpire = true;
				bolt.Lifetime = Math.Clamp( weap?.Timer is > 0.1f and < 9.5f ? weap.Timer : 2.5f, 1.0f, 6.0f );
				bolt.SpinDegreesPerSecond = 90f;
				bolt.ProjectileAnimationName = "clamps";
				bolt.FlightSoundUrl = mount.FindSoundUrl( "railchargefly01.wav" );
				bolt.AttachSoundUrl = mount.FindSoundUrl( "railchargeattach.wav" );
				bolt.ExplosionSoundUrl = mount.FindSoundUrl( "expl_07.wav" ) ?? hitSnd;
				bolt.ImpactSpriteName = string.IsNullOrWhiteSpace( spr ) ? "rldx.spr" : spr;
				bolt.ImpactLightRadius = 260f;
				bolt.SmokeTrailInterval = 0.045f;
				bolt.SmokeMaterialUrl = mount.FindMaterialUrl( "00gsmoke.mat" );
				bolt.SmokeTint = new Color( 1f, 0.9f, 0.75f );

				if ( bolt.SplashDamage <= 0f )
					bolt.SplashDamage = 50f;
				if ( bolt.SplashRadius <= 0f )
					bolt.SplashRadius = 0.5f * _unitScale;
				if ( bolt.SplashForce <= 0f )
					bolt.SplashForce = 240f;
			}
		}

		projGo.NetworkSpawn( true, null );
		SithAwarenessSystem.EmitTargetedBolt( _npc.Scene, _npc.GameObject, projGo, muzzle, bolt.Velocity, SithNpc.GlobalDifficulty );
	}

	private void SpawnLobbedGrenade( SithWeaponTemplate weap, Vector3 muzzle, Vector3 velocity )
	{
		var mount = _npc.ContentMount;
		var go = new GameObject( true, $"{_npc.DisplayName} Thermal Detonator" )
		{
			WorldPosition = muzzle,
			WorldRotation = Rotation.LookAt( velocity.LengthSquared > 1e-4f ? velocity.Normal : Vector3.Forward, Vector3.Up )
		};

		float splashDmg = 50f;
		float splashRad = 200f;
		float splashForce = 220f;
		string spr = "detx.spr";
		string expSnd = mount?.FindSoundUrl( "expl_06.wav" );
		if ( mount is not null && weap is not null )
		{
			ResolveImpactMetadata( mount, weap, out string rSpr, out _, out _, out string rHit, out _, out float rDmg, out float rRad, out float rForce );
			if ( !string.IsNullOrWhiteSpace( rSpr ) ) spr = rSpr;
			if ( !string.IsNullOrWhiteSpace( rHit ) ) expSnd = rHit;
			if ( rDmg > 0f ) splashDmg = rDmg;
			if ( rRad > 0f ) splashRad = rRad;
			if ( rForce > 0f ) splashForce = rForce;
		}

		var thr = go.AddComponent<SithThrowable>();
		thr.Velocity = velocity;
		thr.AngularVelocity = new Angles( 240f, 160f, 90f );
		thr.Gravity = MathF.Abs( _npc.Scene?.PhysicsWorld?.Gravity.z ?? 800f );
		thr.ExplodeOnSurfaceHit = (weap?.TypeFlags & 0x4u) != 0u;
		thr.FuseSeconds = thr.ExplodeOnSurfaceHit
			? Math.Clamp( weap?.Timer ?? 10f, 2f, 10f )
			: Math.Clamp( weap?.Timer ?? 3f, 1.5f, 6f );
		thr.ExplodeOnActorHit = true;
		thr.SplashDamage = splashDmg;
		thr.SplashRadius = splashRad;
		thr.SplashForce = splashForce;
		thr.OwnerObject = _npc.GameObject;
		if ( mount is not null )
		{
			thr.ModelUrl = mount.FindModelUrl( !string.IsNullOrWhiteSpace( weap?.Model3do ) ? weap.Model3do : "det0.3do" );
			thr.BounceSoundUrl = mount.FindSoundUrl( "thermal1.wav" );
			thr.ExplosionSoundUrl = expSnd;
			thr.ImpactSpriteName = spr;
		}

		go.NetworkSpawn( true, null );
		SithAwarenessSystem.Emit( _npc.Scene, SithAwarenessChannel.ActiveThreat, muzzle, _npc.GameObject, 2.0f, go, 1.0f );
	}

	/// <summary>Spawns retail actor_ry.cog's live 3-second ticking thermal detonator (+spec_grenade) on Ree-Yees death.</summary>
	public void SpawnLiveDeathGrenade( Vector3 spawnPos )
	{
		if ( !Networking.IsHost || _npc.Scene is null )
			return;

		var mount = _npc.ContentMount;
		var go = new GameObject( true, $"{_npc.DisplayName} Live Thermal Detonator" )
		{
			WorldPosition = spawnPos,
			WorldRotation = _npc.WorldRotation
		};

		var thr = go.AddComponent<SithThrowable>();
		thr.Velocity = Vector3.Up * 35f + _npc.WorldRotation.Forward * 20f;
		thr.AngularVelocity = new Angles( 90f, 45f, 90f );
		thr.Gravity = MathF.Abs( _npc.Scene?.PhysicsWorld?.Gravity.z ?? 800f );
		thr.FuseSeconds = 3.0f;
		thr.ExplodeOnSurfaceHit = false;
		thr.ExplodeOnActorHit = false;
		thr.SplashDamage = 50f;
		thr.SplashRadius = 200f;
		thr.SplashForce = 220f;
		thr.OwnerObject = _npc.GameObject;
		if ( mount is not null )
		{
			thr.ModelUrl = mount.FindModelUrl( "det0.3do" );
			thr.BounceSoundUrl = mount.FindSoundUrl( "thermal1.wav" );
			thr.ExplosionSoundUrl = mount.FindSoundUrl( "expl_06.wav" );
			thr.ImpactSpriteName = "detx.spr";
		}

		go.NetworkSpawn( true, null );
		SithAwarenessSystem.Emit( _npc.Scene, SithAwarenessChannel.ActiveThreat, spawnPos, _npc.GameObject, 2.5f, go, 3.0f );
	}

	private void ExecuteMeleeStrike( SithWeaponTemplate weap, Vector3 targetPos )
	{
		_npc.Audio.PlayWeaponFire( altFire: true, _npc.EyePosition );
		float range = MathF.Max( MathF.Max( 72f, _npc.MeleeRange ), weap.RangeJku * _unitScale * 1.4f );

		var target = _npc.Brain.CombatTarget;
		if ( !target.IsValid() || target.WorldPosition.Distance( _npc.WorldPosition ) > range )
			return;

		var hitPos = SithAiBrain.GetTargetAimPoint( target );
		bool dealtAny = false;
		foreach ( var dmg in target.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
		{
			var info = new DamageInfo( weap.Damage > 0f ? weap.Damage : _npc.AttackDamage, _npc.GameObject, _npc.GameObject )
			{
				Position = hitPos
			};
			info.Tags.Add( "melee" );
			dmg.OnDamage( info );
			dealtAny = true;
		}

		if ( dealtAny )
		{
			var mount = _npc.ContentMount;
			string hitSfx = mount?.FindSoundUrl( "kbodyhit01.wav" );
			if ( !string.IsNullOrWhiteSpace( hitSfx ) )
				_npc.BroadcastPlaySound( hitSfx, hitPos, 0.85f, -1f, -1f );

			float knockForce = weap.Force > 0f ? Math.Clamp( weap.Force * 3.5f, 90f, 380f ) : 160f;
			var pushDir = (target.WorldPosition - _npc.WorldPosition).WithZ( 0f );
			if ( pushDir.LengthSquared > 1e-4f )
			{
				var impulse = (pushDir.Normal + Vector3.Up * 0.25f).Normal * knockForce;
				if ( target.Components.Get<PlayerController>() is { IsValid: true } pc && pc.Body.IsValid() )
					pc.Body.Velocity += impulse;
				else if ( target.Components.Get<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb )
					rb.Velocity += impulse;
			}
		}
	}

	public Vector3 ComputeMuzzlePosition()
	{
		var eye = _npc.EyePosition;

		if ( _npc.Puppet.HasTurretJoints && _npc.Puppet.TryGetJointBoneTransform( 7, out var barrelTx ) )
			return barrelTx.Position + barrelTx.Rotation.Forward * 10f;

		if ( _npc.Puppet.TryGetPrimaryWeaponBoneTransform( out var boneTx ) )
		{
			var candidate = boneTx.Position + _npc.WorldRotation.Forward * 10f;
			if ( candidate.Distance( eye ) < 80f && !IsOccludedFromEye( eye, candidate ) )
				return candidate;
		}

		Vector3 offsetLocal;
		if ( _actorTemplate is not null && _actorTemplate.FireOffset.LengthSquared > 1e-6f )
		{
			offsetLocal = SithMount.ToSboxPoint( _actorTemplate.FireOffset, _unitScale );
		}
		else
		{
			offsetLocal = new Vector3( 20f, 0f, 8f );
		}

		var worldOrigin = _npc.WorldPosition + Vector3.Up * (_npc.EyeHeight * 0.72f) + _npc.WorldRotation * offsetLocal;
		return IsOccludedFromEye( eye, worldOrigin ) ? eye + _npc.WorldRotation.Forward * 8f : worldOrigin;
	}

	private bool IsOccludedFromEye( Vector3 eye, Vector3 muzzle )
	{
		var tr = _npc.Scene.Trace.Ray( eye, muzzle )
			.WithoutTags( "trigger", "noclip" )
			.IgnoreGameObjectHierarchy( _npc.GameObject )
			.Run();
		return tr.Hit;
	}

	/// <summary>Spawns a usable JK-Pickup weapon drop on NPC death (matching actor_st.cog / actor_io.cog).</summary>
	public void SpawnDeathDrop( Vector3 spawnPos )
	{
		if ( !Networking.IsHost || !SithNpc.EnableWeaponDrops || !_npc.DropWeaponOnDeath || _profile.DropWeaponType is null )
			return;

		var mount = _npc.ContentMount;
		if ( mount is null || _npc.Scene is null )
			return;

		var prefabUrl = SithWeaponCatalog.GetPrefabUrl( _profile.DropWeaponType );
		GameObject dropRoot = null;
		SithWeapon weapon = null;

		if ( !string.IsNullOrWhiteSpace( prefabUrl ) )
		{
			dropRoot = GameObject.GetPrefab( prefabUrl )?.Clone( new CloneConfig
			{
				StartEnabled = true,
				Transform = new Transform( spawnPos, Rotation.FromYaw( _npc.WorldRotation.Yaw() ) )
			} );
			weapon = dropRoot?.Components.Get<SithWeapon>( FindMode.EverythingInSelf );
		}

		if ( !dropRoot.IsValid() || !weapon.IsValid() )
		{
			dropRoot?.Destroy();
			var typeDesc = Game.TypeLibrary.GetType( _profile.DropWeaponType );
			if ( typeDesc is null )
				return;

			dropRoot = new GameObject( true, $"{_npc.DisplayName} Dropped Weapon" )
			{
				WorldPosition = spawnPos,
				WorldRotation = Rotation.FromYaw( _npc.WorldRotation.Yaw() ),
				NetworkMode = NetworkMode.Object
			};
			dropRoot.Tags.Add( "removable", "nocollide_props", "noclip" );
			weapon = (SithWeapon)dropRoot.Components.Create( typeDesc );
			weapon.SetupPickup();

			var col = dropRoot.AddComponent<BoxCollider>();
			col.Scale = new Vector3( 18f, 8f, 8f );
			var rb = dropRoot.AddComponent<Rigidbody>();
			rb.MotionEnabled = false;
		}

		if ( _profile.DropAmmoAmount > 0 )
			weapon.StartingAmmo = _profile.DropAmmoAmount;

		if ( !string.IsNullOrWhiteSpace( _profile.DropModelOverride ) )
		{
			var overrideUrl = mount.FindModelUrl( _profile.DropModelOverride );
			var overrideModel = !string.IsNullOrWhiteSpace( overrideUrl ) ? Model.Load( overrideUrl ) : null;
			if ( overrideModel is not null && !overrideModel.IsError )
			{
				var mr = dropRoot.Components.Get<SkinnedModelRenderer>( FindMode.EverythingInSelf ) ?? dropRoot.AddComponent<SkinnedModelRenderer>();
				mr.Model = overrideModel;
			}
		}

		var dropVel = _npc.WorldRotation.Forward * Game.Random.Float( 35f, 70f )
			+ _npc.WorldRotation.Right * Game.Random.Float( -35f, 35f )
			+ Vector3.Up * Game.Random.Float( 90f, 140f );

		var motion = dropRoot.Components.Get<SithPickupMotion>( FindMode.EverythingInSelf ) ?? dropRoot.AddComponent<SithPickupMotion>();
		motion.Mode = SithPickupMode.JkPickup;
		motion.LaunchDropArc( dropVel );

		var cleanup = dropRoot.Components.Get<SithTemporaryCleanup>( FindMode.EverythingInSelf ) ?? dropRoot.AddComponent<SithTemporaryCleanup>();
		cleanup.Lifetime = 200f;
		cleanup.CancelIfHeldWeapon = true;

		if ( !dropRoot.Network.Active )
			dropRoot.NetworkSpawn( true, null );
	}

	/// <summary>Spawns a flying severed Stormtrooper arm (+stormlimb / stlimb.3do) on killing saber blows.</summary>
	public void SpawnSeveredLimb( Vector3 spawnPos )
	{
		if ( !Networking.IsHost || string.IsNullOrWhiteSpace( _profile.DismemberLimbModel ) || _npc.Scene is null )
			return;

		var mount = _npc.ContentMount;
		var modelUrl = mount?.FindModelUrl( _profile.DismemberLimbModel );
		if ( string.IsNullOrWhiteSpace( modelUrl ) || Model.Load( modelUrl ) is not { IsError: false } model )
			return;

		var limbGo = new GameObject( true, "Severed Limb" )
		{
			WorldPosition = spawnPos,
			WorldRotation = _npc.WorldRotation,
			NetworkMode = NetworkMode.Object
		};
		limbGo.Tags.Add( "removable", "nocollide_props" );

		limbGo.AddComponent<ModelRenderer>().Model = model;
		var col = limbGo.AddComponent<ModelCollider>();
		col.Model = model;
		var rb = limbGo.AddComponent<Rigidbody>();
		// Match actor_st.cog: SetThingVel(newThing, '0.0 0.7 1.4') in Sith coords.
		var launchLocal = SithMount.ToSboxDirection( new Vector3( 0f, 0.7f, 1.4f ) ) * (_unitScale * 0.45f);
		rb.Velocity = _npc.WorldRotation * launchLocal;
		rb.AngularVelocity = new Vector3( Game.Random.Float( -8f, 8f ), Game.Random.Float( -8f, 8f ), Game.Random.Float( -8f, 8f ) );

		var cleanup = limbGo.AddComponent<SithTemporaryCleanup>();
		cleanup.Lifetime = 30f;

		limbGo.NetworkSpawn( true, null );
	}

	private Color ResolveBoltColor( SithWeaponTemplate weap )
	{
		if ( _npc.Faction == "sith_rebel" )
			return new Color( 0.2f, 1f, 0.35f );

		var weapName = (weap?.Name ?? string.Empty).ToLowerInvariant();
		if ( weapName.Contains( "lasercannon" ) )
			return new Color( 1f, 0.22f, 0.1f ); // AT-ST heavy twin laser cannon
		if ( weapName.Contains( "turretlaser" ) )
			return new Color( 0.25f, 0.9f, 1f ); // Auto-turret cyan bolt
		if ( weapName.Contains( "probedroid" ) )
			return new Color( 1f, 0.3f, 0.12f ); // Probe droid red-orange bolt
		if ( weapName.Contains( "remotelaser" ) )
			return new Color( 1f, 0.95f, 0.45f ); // Training remote sting bolt

		var mdl = (weap?.Model3do ?? string.Empty).ToLowerInvariant();
		if ( mdl.Contains( "bry1" ) )
			return new Color( 0.25f, 1f, 0.2f ); // Imperial Officer / Greedo green-yellow +ebolt
		if ( mdl.Contains( "bow0" ) || mdl.Contains( "bow1" ) )
			return new Color( 0.25f, 1f, 0.35f ); // Tusken Bowcaster bright green +ebow
		if ( mdl.Contains( "rpt0" ) )
			return new Color( 1f, 0.85f, 0.25f ); // Imperial Repeater yellow-gold +eball
		if ( mdl.Contains( "rld0" ) )
			return new Color( 1f, 0.45f, 0.12f ); // Rail Detonator charge glow
		if ( mdl.Contains( "con0" ) )
			return new Color( 0.25f, 0.9f, 1f ); // Bossk Concussion Rifle cyan shockwave

		return _npc.BoltColor;
	}

	private void ResolveImpactMetadata(
		SithMount mount,
		SithWeaponTemplate weap,
		out string spriteName,
		out float lifetime,
		out float blastTime,
		out string hitSoundUrl,
		out string fleshHitSoundUrl,
		out float splashDamage,
		out float splashRadius,
		out float splashForce )
	{
		spriteName = "bryx.spr";
		lifetime = 0.5f;
		blastTime = 0.3f;
		hitSoundUrl = mount.FindSoundUrl( "shothit02.wav" );
		fleshHitSoundUrl = mount.FindSoundUrl( "kbodyhit01.wav" );
		splashDamage = 0f;
		splashRadius = 0f;
		splashForce = 0f;

		if ( weap is null || mount.Templates is not { } cat )
			return;

		if ( !string.IsNullOrWhiteSpace( weap.ExplodeTemplate ) &&
			cat.TryGetExplosion( weap.ExplodeTemplate, out var exp ) )
		{
			if ( !string.IsNullOrWhiteSpace( exp.Sprite ) )
				spriteName = exp.Sprite;
			if ( exp.Timer > 0.05f )
				lifetime = exp.Timer;
			if ( exp.BlastTime > 0.05f )
				blastTime = exp.BlastTime;
			if ( exp.Damage > 0f && exp.RangeJku > 0f )
			{
				splashDamage = exp.Damage;
				splashRadius = exp.RangeJku * _unitScale;
				splashForce = exp.Force * 2.5f;
			}

			if ( !string.IsNullOrWhiteSpace( exp.SoundClass ) && mount.FindSoundClass( exp.SoundClass ) is { } expSnd )
			{
				var create = expSnd.GetAll( "create" );
				if ( create.Count > 0 && mount.FindSoundUrl( create[0].WavFile ) is { } url )
					hitSoundUrl = url;
			}
		}

		if ( !string.IsNullOrWhiteSpace( weap.FleshHitTemplate ) &&
			cat.TryGetExplosion( weap.FleshHitTemplate, out var fleshExp ) &&
			!string.IsNullOrWhiteSpace( fleshExp.SoundClass ) &&
			mount.FindSoundClass( fleshExp.SoundClass ) is { } fleshSnd )
		{
			var create = fleshSnd.GetAll( "create" );
			if ( create.Count > 0 && mount.FindSoundUrl( create[0].WavFile ) is { } url )
				fleshHitSoundUrl = url;
		}
	}
}
