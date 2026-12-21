using System;

namespace Source1.R5;

/// <summary>
/// Authentic Apex Legends ability projectiles &amp; deployed hazards for:
/// 1. Sparrow's Stinger Bolt (<see cref="ApexStingerBolt"/>) — sticks into surfaces/targets, arms, and fires 6 LOS shock waves.
/// 2. Ballistic's Whistler Smart Bullet (<see cref="ApexWhistlerBullet"/>) — homes onto locked targets or plants an AOE smart-bullet trap.
/// 3. Fuse's Motherlode Mortar (<see cref="ApexMotherlodeMortar"/> + <see cref="ApexMotherlodeShell"/>) — high-arc mortar airbursting into a 16-shell Ring of Thermite Fire.
/// </summary>
[Hide]
public sealed class ApexStingerBolt : Component, Component.IDamageable
{
	public GameObject Attacker;
	public Vector3 Velocity;
	public float DirectDamage = 40f;
	public float ShockDamage = 20f;
	public float ShockRadius = 340f;
	public int MaxPulses = 6;

	private bool _stuck;
	private bool _armed;
	private float _health = 200f;
	private int _pulsesFired;
	private TimeSince _age = 0;
	private TimeSince _sinceStuck;
	private TimeSince _sincePulse;
	private Vector3 _stickNormal = Vector3.Up;
	private PointLight _light;
	private GameObject _trailVfx;
	private readonly List<(Vector3 To, TimeSince Age)> _arcs = [];

	public static ApexStingerBolt Launch( Scene scene, GameObject attacker, Vector3 origin, Vector3 direction, float chargeFrac )
	{
		if ( scene is null ) return null;
		var go = new GameObject( scene, true, "r5_sparrow_stinger_bolt" );
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( direction, Vector3.Up );

		var mr = go.AddComponent<ModelRenderer>();
		var mdl = Model.Load( "mount://r5/mdl/props/arrow/sparrow_ult_arrow.rmdl.vmdl" );
		if ( mdl is { IsValid: true, IsError: false } )
			mr.Model = mdl;

		var bolt = go.AddComponent<ApexStingerBolt>();
		bolt.Attacker = attacker;
		var speed = MathX.Lerp( 2600f, 5200f, Math.Clamp( chargeFrac, 0f, 1f ) );
		bolt.Velocity = direction.Normal * speed;
		bolt.DirectDamage = MathX.Lerp( 25f, 45f, Math.Clamp( chargeFrac, 0f, 1f ) );
		return bolt;
	}

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.18f, 0.85f, 1.0f ) * 4.5f;
		_light.Radius = 190f;
		_light.Shadows = false;

		var fxGo = new GameObject( GameObject, true, "stinger_trail" );
		fxGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var vfx = fxGo.AddComponent<ApexVfxPlayer>();
		vfx.EffectName = "P_sprw_ult_arrow_trail";
		vfx.Loop = true;
		_trailVfx = fxGo;
	}

	protected override void OnUpdate()
	{
		var dt = MathF.Min( Time.Delta, 0.05f );

		// Draw active electric zap beams from the anchored bolt to struck targets
		for ( int i = _arcs.Count - 1; i >= 0; i-- )
		{
			if ( _arcs[i].Age > 0.28f )
			{
				_arcs.RemoveAt( i );
				continue;
			}
			DrawElectricArc( WorldPosition + _stickNormal * 12f, _arcs[i].To );
		}

		if ( !_stuck )
		{
			if ( _age > 6.0f ) { GameObject.Destroy(); return; }
			// Authentic slight arrow drop after initial flat flight
			if ( _age > 0.25f )
				Velocity += Vector3.Down * (420f * dt);

			var step = Velocity * dt;
			var tr = Scene.Trace.Ray( WorldPosition, WorldPosition + step )
				.Radius( 4f )
				.IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( Attacker )
				.WithoutTags( "trigger" )
				.Run();

			if ( tr.Hit )
			{
				WorldPosition = tr.EndPosition;
				_stickNormal = tr.Normal.LengthSquared > 0.01f ? tr.Normal.Normal : Vector3.Up;
				WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up );
				Stick( tr.GameObject );
				return;
			}

			WorldPosition += step;
			if ( Velocity.LengthSquared > 1f )
				WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up );
			return;
		}

		// Stuck Stinger Bolt: arm for 1.1s then pulse electric shock waves across ShockRadius!
		var pulseVis = 0.55f + 0.45f * MathF.Sin( Time.Now * (_armed ? 14f : 7f) );
		if ( _light.IsValid() )
		{
			_light.LightColor = new Color( 0.15f, 0.88f, 1.0f ) * (_armed ? 6.5f * pulseVis : 3.5f * pulseVis);
			_light.Radius = _armed ? ShockRadius * 0.9f : 160f;
		}

		// Draw crisp holographic energy hazard ring on the ground / anchor plane
		DrawHazardRing( WorldPosition + _stickNormal * 6f, _stickNormal, _armed ? ShockRadius : ShockRadius * Math.Clamp( _sinceStuck / 1.1f, 0.1f, 1f ),
			_armed ? new Color( 0.20f, 0.92f, 1.0f, 0.65f ) : new Color( 0.45f, 0.95f, 1.0f, 0.35f ) );

		if ( !_armed )
		{
			if ( _sinceStuck >= 1.1f )
			{
				_armed = true;
				_sincePulse = 10f; // Fire first shock pulse immediately!
				ApexMilesPlayer.PlayAt( "Sparrow_Ult_Arrow_AcquireTarget_1p", WorldPosition, 0.90f );
			}
			return;
		}

		if ( _sincePulse >= 1.0f )
		{
			_sincePulse = 0;
			FireShockPulse();
			_pulsesFired++;
			if ( _pulsesFired >= MaxPulses )
			{
				ApexEffects.SpawnExplosion( Scene, WorldPosition, new Color( 0.2f, 0.9f, 1f ), 140f, 0.35f );
				GameObject.Destroy();
			}
		}
	}

	private void Stick( GameObject hitGo )
	{
		_stuck = true;
		_sinceStuck = 0;
		if ( _trailVfx.IsValid() ) _trailVfx.Destroy();

		var col = AddComponent<SphereCollider>();
		col.Radius = 14f;

		if ( hitGo.IsValid() )
		{
			if ( hitGo.Components.GetInAncestorsOrSelf<IDamageable>() is { } target )
				target.OnDamage( new DamageInfo( DirectDamage, Attacker, GameObject ) { Position = WorldPosition } );
			if ( hitGo.Components.GetInAncestorsOrSelf<Rigidbody>() is not null || hitGo.Components.GetInAncestorsOrSelf<ApexTridentVehicle>() is not null )
				GameObject.SetParent( hitGo, keepWorldPosition: true );
		}

		ApexEffects.SpawnImpact( Scene, WorldPosition, _stickNormal, ApexAmmoTheme.Energy );
		ApexMilesPlayer.PlayAt( "Generic_Sparrow_Ult_Arrow_Impact_1p_vs_3p", WorldPosition, 0.95f );
	}

	private void FireShockPulse()
	{
		var anchor = WorldPosition + _stickNormal * 14f;
		ApexEffects.SpawnExplosion( Scene, anchor, new Color( 0.22f, 0.92f, 1.0f ), ShockRadius * 0.45f, 0.28f );
		ApexMilesPlayer.PlayAt( "Sparrow_Ult_Arrow_AttackZap_Friendly", anchor, 0.85f );

		var hitTargets = new HashSet<GameObject>();
		foreach ( var go in Scene.FindInPhysics( new Sphere( anchor, ShockRadius ) ) )
		{
			var root = go.Root;
			if ( root == GameObject.Root || root == Attacker?.Root || !hitTargets.Add( root ) )
				continue;
			if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is not { } target )
				continue;

			var targetPos = go.WorldPosition + Vector3.Up * 32f;
			// Line-of-sight check matching real Sparrow Stinger Bolt behavior
			var los = Scene.Trace.Ray( anchor, targetPos )
				.IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( root )
				.WithoutTags( "trigger", "player" )
				.Run();
			if ( los.Hit && los.Fraction < 0.90f )
				continue;

			target.OnDamage( new DamageInfo( ShockDamage, Attacker, GameObject ) { Position = targetPos } );
			if ( go.Components.GetInAncestorsOrSelf<ApexPlayerMovement>() is { } pm )
				pm.ApplyStunSlow( 0.9f, 0.65f );
			_arcs.Add( (targetPos, 0) );
		}
	}

	private void DrawElectricArc( Vector3 a, Vector3 b )
	{
		const int segs = 6;
		var prev = a;
		for ( int i = 1; i <= segs; i++ )
		{
			var t = i / (float)segs;
			var p = Vector3.Lerp( a, b, t );
			if ( i < segs )
				p += Vector3.Random * 10f;
			DebugOverlay.Line( prev, p, new Color( 0.25f, 0.95f, 1.0f, 0.95f ), 0.04f );
			prev = p;
		}
	}

	private void DrawHazardRing( Vector3 center, Vector3 normal, float radius, Color color )
	{
		var up = normal.LengthSquared > 0.01f ? normal.Normal : Vector3.Up;
		var tangent = Vector3.Cross( up, MathF.Abs( up.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
		var bitangent = Vector3.Cross( up, tangent ).Normal;
		const int steps = 28;
		var prev = center + tangent * radius;
		for ( int i = 1; i <= steps; i++ )
		{
			var ang = i * (MathF.PI * 2f / steps);
			var next = center + (tangent * MathF.Cos( ang ) + bitangent * MathF.Sin( ang )) * radius;
			DebugOverlay.Line( prev, next, color, 0.03f );
			prev = next;
		}
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		_health -= damage.Damage;
		if ( _health <= 0f )
		{
			ApexEffects.SpawnExplosion( Scene, WorldPosition, new Color( 0.2f, 0.9f, 1f ), 120f, 0.3f );
			GameObject.Destroy();
		}
	}
}

/// <summary>
/// Authentic Ballistic Whistler Smart Bullet (<c>mdl/Weapons/ballistic_tact_projectile.rmdl</c>):
/// homes smoothly onto a locked target (20 direct + 30 overheat electric burst), or plants a 15s AOE Smart-Bullet Trap when fired at surfaces!
/// </summary>
[Hide]
public sealed class ApexWhistlerBullet : Component
{
	public GameObject Attacker;
	public GameObject LockedTarget;
	public Vector3 Velocity;

	private bool _planted;
	private TimeSince _age = 0;
	private TimeSince _sincePlanted;
	private TimeSince _sinceScan;
	private Vector3 _plantNormal = Vector3.Up;
	private PointLight _light;
	private List<SoundHandle> _loopSounds = [];

	public static ApexWhistlerBullet Launch( Scene scene, GameObject attacker, Vector3 origin, Vector3 direction, GameObject lockedTarget )
	{
		if ( scene is null ) return null;
		var go = new GameObject( scene, true, "r5_ballistic_whistler_bullet" );
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( direction, Vector3.Up );

		var mr = go.AddComponent<ModelRenderer>();
		var mdl = Model.Load( "mount://r5/mdl/Weapons/ballistic_tact_projectile.rmdl.vmdl" );
		if ( mdl is { IsValid: true, IsError: false } )
			mr.Model = mdl;

		var b = go.AddComponent<ApexWhistlerBullet>();
		b.Attacker = attacker;
		b.LockedTarget = lockedTarget;
		b.Velocity = direction.Normal * (lockedTarget.IsValid() ? 1650f : 2200f);
		return b;
	}

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 1.0f, 0.58f, 0.14f ) * 4f;
		_light.Radius = 120f;
		_light.Shadows = false;

		var fxGo = new GameObject( GameObject, true, "whistler_trail" );
		fxGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var vfx = fxGo.AddComponent<ApexVfxPlayer>();
		vfx.EffectName = "P_clbr_tac_trail";
		vfx.Loop = true;

		_loopSounds = ApexMilesPlayer.Play( "Ballistic_Tac_Projectile_3p", GameObject, world: true, volume: 0.75f, loop: true );
	}

	protected override void OnUpdate()
	{
		var dt = MathF.Min( Time.Delta, 0.05f );

		if ( _planted )
		{
			if ( _sincePlanted >= 15.0f )
			{
				ApexMilesPlayer.PlayAt( "Ballistic_Tac_AOE_End_3P", WorldPosition, 0.75f );
				GameObject.Destroy();
				return;
			}

			// Pulsing smart-bullet trap perimeter
			DrawTrapRing( WorldPosition + _plantNormal * 6f, _plantNormal, 180f, new Color( 1.0f, 0.52f, 0.12f, 0.60f ) );

			if ( _sinceScan >= 0.15f )
			{
				_sinceScan = 0;
				foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 180f ) ) )
				{
					if ( go.Root == Attacker?.Root || go.Root == GameObject.Root ) continue;
					if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is null ) continue;
					// Launch homing strike straight at the intruder!
					_planted = false;
					LockedTarget = go.Root;
					WorldPosition += _plantNormal * 18f;
					Velocity = (TargetAimPoint( LockedTarget ) - WorldPosition).Normal * 1850f;
					StopLoopSounds();
					_loopSounds = ApexMilesPlayer.Play( "Ballistic_Tac_Projectile_3p", GameObject, world: true, volume: 0.85f, loop: true );
					return;
				}
			}
			return;
		}

		if ( _age > 5.0f ) { GameObject.Destroy(); return; }

		// Homing steering toward LockedTarget!
		if ( LockedTarget.IsValid() )
		{
			var targetPt = TargetAimPoint( LockedTarget );
			var toTarget = targetPt - WorldPosition;
			var dist = toTarget.Length;
			if ( dist <= 46f )
			{
				HitTarget( LockedTarget, targetPt );
				return;
			}
			var desiredVel = toTarget.Normal * 1950f;
			Velocity = Vector3.Lerp( Velocity, desiredVel, MathF.Min( 1f, dt * 11f ) );
		}

		var step = Velocity * dt;
		var tr = Scene.Trace.Ray( WorldPosition, WorldPosition + step )
			.Radius( 5f )
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( Attacker )
			.WithoutTags( "trigger" )
			.Run();

		if ( tr.Hit )
		{
			if ( tr.GameObject.IsValid() && tr.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is not null )
			{
				HitTarget( tr.GameObject, tr.EndPosition );
				return;
			}

			// Plant as an AOE Smart-Bullet Trap on the hit surface!
			WorldPosition = tr.EndPosition;
			_plantNormal = tr.Normal.LengthSquared > 0.01f ? tr.Normal.Normal : Vector3.Up;
			_planted = true;
			_sincePlanted = 0;
			LockedTarget = null;
			StopLoopSounds();
			ApexMilesPlayer.PlayAt( "Ballistic_Tac_AOE_Start_3P", WorldPosition, 0.85f );
			_loopSounds = ApexMilesPlayer.Play( "Ballistic_Tac_AOE_Electricity_3P", GameObject, world: true, volume: 0.65f, loop: true );
			ApexEffects.SpawnImpact( Scene, WorldPosition, _plantNormal, ApexAmmoTheme.Energy );
			return;
		}

		WorldPosition += step;
		if ( Velocity.LengthSquared > 1f )
			WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up );
	}

	private void HitTarget( GameObject targetGo, Vector3 hitPos )
	{
		if ( targetGo.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmg )
		{
			// Direct smart-bullet hit (20) + overheat electric shock burst (30) = 50 total!
			dmg.OnDamage( new DamageInfo( 50f, Attacker, GameObject ) { Position = hitPos } );
		}
		if ( targetGo.Components.GetInAncestorsOrSelf<ApexPlayerMovement>() is { } pm )
			pm.ApplyStunSlow( 1.5f, 0.72f );

		ApexEffects.SpawnExplosion( Scene, hitPos, new Color( 1.0f, 0.55f, 0.14f ), 150f, 0.35f );
		ApexMilesPlayer.PlayAt( "Ballistic_Tac_AOE_Start_3P", hitPos, 0.90f );
		GameObject.Destroy();
	}

	internal static Vector3 TargetAimPoint( GameObject target )
	{
		if ( !target.IsValid() ) return Vector3.Zero;
		return target.WorldPosition + Vector3.Up * 38f;
	}

	private void DrawTrapRing( Vector3 center, Vector3 normal, float radius, Color color )
	{
		var up = normal.LengthSquared > 0.01f ? normal.Normal : Vector3.Up;
		var tangent = Vector3.Cross( up, MathF.Abs( up.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
		var bitangent = Vector3.Cross( up, tangent ).Normal;
		const int steps = 24;
		var prev = center + tangent * radius;
		for ( int i = 1; i <= steps; i++ )
		{
			var ang = i * (MathF.PI * 2f / steps);
			var next = center + (tangent * MathF.Cos( ang ) + bitangent * MathF.Sin( ang )) * radius;
			DebugOverlay.Line( prev, next, color, 0.03f );
			prev = next;
		}
	}

	private void StopLoopSounds()
	{
		foreach ( var h in _loopSounds )
			if ( h.IsValid() ) h.Stop( 0.15f );
		_loopSounds.Clear();
	}

	protected override void OnDestroy() => StopLoopSounds();
}

/// <summary>
/// Authentic Fuse Motherlode ("Wally") Mortar Canister (<c>mdl/Weapons/fuse_launcher/fuse_launcher_bomb.rmdl</c>):
/// launches high into the sky along a true ballistic arc toward the airburst point directly above the targeted ground ring,
/// detonates mid-air, and rains 16 thermite sub-munitions down onto a 350u-radius Ring of Fire!
/// </summary>
[Hide]
public sealed class ApexMotherlodeMortar : Component
{
	public const float RingRadius = 350f;
	public const int RingSegments = 24;

	public GameObject Attacker;
	public Vector3 TargetCenter;

	private Vector3 _startPos;
	private Vector3 _airburstPos;
	private float _flightDuration;
	private float _arcPeakBoost;
	private TimeSince _age = 0;
	private bool _detonated;

	public static Vector3 FindTargetGroundPoint( Scene scene, PlayerController player, float maxRange = 3600f )
	{
		if ( scene is null || !player.IsValid() ) return Vector3.Zero;
		var eye = player.EyePosition;
		var fwd = player.EyeTransform.Forward;
		var tr = scene.Trace.Ray( eye, eye + fwd * maxRange )
			.IgnoreGameObjectHierarchy( player.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();

		if ( tr.Hit )
		{
			if ( Vector3.Dot( tr.Normal, Vector3.Up ) >= 0.4f )
				return tr.EndPosition;
			// Hit a wall — drop straight down in front of it to find the ground
			var drop = scene.Trace.Ray( tr.EndPosition + tr.Normal * 32f, tr.EndPosition + tr.Normal * 32f - Vector3.Up * 1200f )
				.IgnoreGameObjectHierarchy( player.GameObject.Root )
				.WithoutTags( "trigger" )
				.Run();
			return drop.Hit ? drop.EndPosition : tr.EndPosition;
		}

		// Aimed into the sky — drop straight down from max horizontal range onto terrain
		var skyPt = eye + fwd.WithZ( 0 ).Normal * 1800f + Vector3.Up * 600f;
		var ground = scene.Trace.Ray( skyPt, skyPt - Vector3.Up * 3000f )
			.IgnoreGameObjectHierarchy( player.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();
		return ground.Hit ? ground.EndPosition : eye + fwd * 1200f;
	}

	public static ApexMotherlodeMortar Launch( Scene scene, GameObject attacker, Vector3 muzzlePos, Vector3 targetCenter )
	{
		if ( scene is null ) return null;
		var go = new GameObject( scene, true, "r5_fuse_motherlode_mortar" );
		go.WorldPosition = muzzlePos;

		var mr = go.AddComponent<ModelRenderer>();
		var mdl = Model.Load( "mount://r5/mdl/Weapons/fuse_launcher/fuse_launcher_bomb.rmdl.vmdl" );
		if ( mdl is { IsValid: true, IsError: false } )
			mr.Model = mdl;

		var mortar = go.AddComponent<ApexMotherlodeMortar>();
		mortar.Attacker = attacker;
		mortar.TargetCenter = targetCenter;
		mortar._startPos = muzzlePos;
		mortar._airburstPos = targetCenter + Vector3.Up * 440f;
		var horizDist = (targetCenter - muzzlePos).WithZ( 0 ).Length;
		mortar._flightDuration = Math.Clamp( 0.65f + horizDist / 2400f, 0.70f, 1.85f );
		mortar._arcPeakBoost = Math.Clamp( 240f + horizDist * 0.22f, 240f, 680f );
		return mortar;
	}

	protected override void OnStart()
	{
		var light = AddComponent<PointLight>();
		light.LightColor = new Color( 1.0f, 0.50f, 0.10f ) * 6f;
		light.Radius = 220f;
		light.Shadows = false;

		var fxGo = new GameObject( GameObject, true, "motherlode_contrail" );
		fxGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var vfx = fxGo.AddComponent<ApexVfxPlayer>();
		vfx.EffectName = "P_mortar_projectile_lingering_contrail";
		vfx.Loop = true;
	}

	protected override void OnUpdate()
	{
		if ( _detonated ) return;
		var t = Math.Clamp( _age / MathF.Max( 0.1f, _flightDuration ), 0f, 1f );
		var nextPos = Vector3.Lerp( _startPos, _airburstPos, t ) + Vector3.Up * (4f * t * (1f - t) * _arcPeakBoost);

		// Check if we hit a ceiling/roof on the way up (early airburst right beneath the roof!)
		var step = nextPos - WorldPosition;
		if ( step.LengthSquared > 1f )
		{
			var tr = Scene.Trace.Ray( WorldPosition, nextPos )
				.Radius( 6f )
				.IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( Attacker )
				.WithoutTags( "trigger" )
				.Run();
			if ( tr.Hit )
			{
				WorldPosition = tr.EndPosition + tr.Normal * 16f;
				Airburst();
				return;
			}
			WorldRotation = Rotation.LookAt( step.Normal, Vector3.Up );
		}

		WorldPosition = nextPos;
		if ( t >= 1f )
			Airburst();
	}

	private void Airburst()
	{
		if ( _detonated ) return;
		_detonated = true;

		var burstPos = WorldPosition;
		ApexEffects.SpawnExplosion( Scene, burstPos, new Color( 1.0f, 0.45f, 0.08f ), 320f, 0.60f );
		ApexMilesPlayer.PlayAt( "Fuse_Ultimate_Breachmode_Firebomb_Explosion", burstPos, 1.0f );
		ApexMilesPlayer.PlayAt( "Fuse_Ultimate_BreachMode_Firebomb_Trails", burstPos, 0.90f );

		// Shower 16 thermite sub-munitions outward & down onto the 350u-radius Ring of Fire!
		for ( int i = 0; i < RingSegments; i++ )
		{
			var ang = i * (MathF.PI * 2f / RingSegments);
			var dir = new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f );
			var ringSky = TargetCenter + dir * RingRadius + Vector3.Up * 260f;
			var dropTr = Scene.Trace.Ray( ringSky, ringSky - Vector3.Up * 1100f )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "player" )
				.Run();
			var landPos = dropTr.Hit ? dropTr.EndPosition : TargetCenter + dir * RingRadius;
			ApexMotherlodeShell.Launch( Scene, Attacker, burstPos, landPos, i );
		}

		GameObject.Destroy();
	}
}

/// <summary>One of the 16 falling thermite firebombs spawned by <see cref="ApexMotherlodeMortar"/>.</summary>
[Hide]
public sealed class ApexMotherlodeShell : Component
{
	public GameObject Attacker;
	private Vector3 _start;
	private Vector3 _target;
	private float _duration;
	private int _ringIndex;
	private TimeSince _age = 0;

	public static void Launch( Scene scene, GameObject attacker, Vector3 burstPos, Vector3 landPos, int index )
	{
		var go = new GameObject( scene, true, $"r5_motherlode_shell_{index}" );
		go.WorldPosition = burstPos;
		var mr = go.AddComponent<ModelRenderer>();
		var mdl = Model.Load( "mount://r5/mdl/props/fuse_mortar_shell/fuse_mortar_shell.rmdl.vmdl" );
		if ( mdl is { IsValid: true, IsError: false } )
			mr.Model = mdl;

		var s = go.AddComponent<ApexMotherlodeShell>();
		s.Attacker = attacker;
		s._start = burstPos;
		s._target = landPos;
		s._ringIndex = index;
		s._duration = 0.42f + (index % 4) * 0.045f;
	}

	protected override void OnStart()
	{
		var fxGo = new GameObject( GameObject, true, "shell_contrail" );
		fxGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var vfx = fxGo.AddComponent<ApexVfxPlayer>();
		vfx.EffectName = "P_mortar_projectile_contrail";
		vfx.Loop = true;
	}

	protected override void OnUpdate()
	{
		var t = Math.Clamp( _age / MathF.Max( 0.05f, _duration ), 0f, 1f );
		// Outward spread + accelerating downward plunge
		var horiz = Vector3.Lerp( _start.WithZ( 0 ), _target.WithZ( 0 ), MathF.Sqrt( t ) );
		var z = MathX.Lerp( _start.z, _target.z, t * t );
		var next = horiz.WithZ( z );
		var delta = next - WorldPosition;
		if ( delta.LengthSquared > 0.1f )
			WorldRotation = Rotation.LookAt( delta.Normal, Vector3.Up );
		WorldPosition = next;

		if ( t >= 1f )
		{
			Ignite();
			GameObject.Destroy();
		}
	}

	private void Ignite()
	{
		var fire = new GameObject( Scene, true, "r5_motherlode_flame" );
		fire.WorldPosition = _target;
		var burn = fire.AddComponent<ApexThermiteFlame>();
		burn.Attacker = Attacker;
		burn.Duration = 12.0f;
		burn.ScaleBoost = 2.6f;

		if ( _ringIndex % 4 == 0 )
		{
			ApexEffects.SpawnExplosion( Scene, _target, new Color( 1.0f, 0.44f, 0.08f ), 150f, 0.35f );
			ApexMilesPlayer.PlayAt( _ringIndex == 0 ? "Firebomb_Mortar_Ring_Flame_Start" : "Firebomb_Mortar_Ring_Flame_Burn", _target, 0.80f );
		}

		foreach ( var go in Scene.FindInPhysics( new Sphere( _target, 75f ) ) )
		{
			if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is { } target )
				target.OnDamage( new DamageInfo( 35f, Attacker, GameObject ) { Position = _target } );
		}
	}
}

/// <summary>
/// Authentic Apex Legends Throwing Knife projectile: fast high-damage spinning blade (100 body / 200 headshot)
/// that arcs lightly, deals crisp impact/headshot feedback, and embeds cleanly into struck surfaces.
/// </summary>
[Hide]
public sealed class ApexThrowingKnifeProjectile : Component
{
	public GameObject Attacker;
	public Vector3 Velocity;
	public float BodyDamage = 100f;
	public float HeadshotDamage = 200f;

	private bool _stuck;
	private TimeSince _age = 0;
	private TimeSince _sinceStuck;
	private float _spinPitch;

	public static ApexThrowingKnifeProjectile Launch( Scene scene, GameObject attacker, Vector3 origin, Vector3 direction )
	{
		if ( !scene.IsValid() ) return null;
		var go = new GameObject( scene, true, "r5_thrown_knife" );
		go.WorldPosition = origin;
		go.WorldRotation = Rotation.LookAt( direction, Vector3.Up );

		var mr = go.AddComponent<ModelRenderer>();
		var mdl = Model.Load( "mount://r5/mdl/techart/mshop/weapons/class/cqc/throwingknife/throwingknife_base_w.rmdl.vmdl" );
		if ( mdl is { IsValid: true, IsError: false } )
			mr.Model = mdl;

		var knife = go.AddComponent<ApexThrowingKnifeProjectile>();
		knife.Attacker = attacker;
		knife.Velocity = direction.Normal * 2650f + Vector3.Up * 75f;
		return knife;
	}

	protected override void OnUpdate()
	{
		if ( _stuck )
		{
			if ( _sinceStuck > 12f ) GameObject.Destroy();
			return;
		}

		if ( _age > 5f )
		{
			GameObject.Destroy();
			return;
		}

		var dt = MathF.Min( Time.Delta, 0.05f );
		Velocity += Vector3.Down * (480f * dt);
		var step = Velocity * dt;
		var next = WorldPosition + step;

		var tr = Scene.Trace.Ray( WorldPosition, next )
			.IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( Attacker )
			.WithoutTags( "trigger" )
			.Run();

		if ( tr.Hit )
		{
			WorldPosition = tr.HitPosition - Velocity.Normal * 3f;
			WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up );
			_stuck = true;
			_sinceStuck = 0;

			var isFlesh = false;
			if ( tr.GameObject.IsValid() && tr.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } target )
			{
				var npc = tr.GameObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>();
				isFlesh = npc.IsValid();
				var isHead = isFlesh && tr.HitPosition.z >= npc.WorldPosition.z + 56f;
				var dmg = isHead ? HeadshotDamage : BodyDamage;
				target.OnDamage( new DamageInfo( dmg, Attacker, GameObject ) { Position = tr.HitPosition } );
				if ( Attacker.IsValid() && Attacker.Components.GetInAncestorsOrSelf<ApexPlayerVitals>() is { } vitals )
				{
					var sh = tr.GameObject.Components.GetInAncestorsOrSelf<ApexNpcShield>();
					vitals.OnDamageDealt( dmg, tr.HitPosition, isHead, sh.IsValid() && sh.Shield > 0f ? sh.TierColor : null );
				}
				GameObject.SetParent( tr.GameObject, true );
			}

			ApexEffects.SpawnImpact( Scene, tr.HitPosition, tr.Normal, ApexAmmoTheme.Arrows, isFlesh );
			ApexMilesPlayer.PlayAt( isFlesh ? "player_melee_impact_flesh_1p_vs_3p" : "Player_Melee_Impact_Default_1p_vs_3p", tr.HitPosition, 0.9f );
			return;
		}

		WorldPosition = next;
		_spinPitch += dt * 1080f;
		WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up ) * Rotation.FromPitch( _spinPitch );
	}
}
