using System;
using System.Collections.Generic;
using Sandbox;

namespace Source1.R5;

/// <summary>
/// Authentic Apex Legends Gravity Cannon (Storm Point <c>script_gravity_cannon</c> paired with <c>GRAVITY_CANNON</c>
/// models, matching <c>sh_jump_pads.gnut</c>):
/// - Stepping onto the pad (on foot or in a Trident Hovercraft!) triggers a 1.0s charge spool-up with
///   <c>P_toy_gravity_cannon_charge</c> VFX, charging glow, and audio.
/// - Solves the exact ballistic trajectory to <see cref="LandingLocation"/> so the player or Trident arcs
///   across the map and lands right on the receiving cannon pad with smooth air control!
/// </summary>
[Title( "Apex Gravity Cannon" ), Category( "Source 1" )]
public sealed class ApexGravityCannon : Component
{
	[Property] public Vector3 LandingLocation { get; set; }
	[Property] public float DefaultLaunchRange { get; set; } = 2200f;
	[Property] public float TriggerRadius { get; set; } = 92f;
	[Property] public float ChargeDelay { get; set; } = 1.0f;
	[Property] public float Gravity { get; set; } = 780f;

	private bool _charging;
	private TimeSince _chargeTimer;
	private TimeSince _cooldown = 5f;
	private PointLight _chargeLight;
	private GameObject _chargeVfx;
	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private string _idleClip;
	private string _fireClip;
	private bool _clipsChecked;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		var lightObj = new GameObject( GameObject, true, "grav_cannon_light" );
		lightObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		lightObj.LocalPosition = Vector3.Up * 36f;
		_chargeLight = lightObj.AddComponent<PointLight>();
		_chargeLight.LightColor = new Color( 0.2f, 0.72f, 1.0f ) * 1.4f;
		_chargeLight.Radius = 260f;
		_chargeLight.Shadows = false;
	}

	private void EnsureAnim()
	{
		if ( _clipsChecked ) return;
		_renderer ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_renderer.IsValid() || _renderer.Model is not { IsValid: true, IsError: false } mdl )
			return;
		_clipsChecked = true;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs.All.Count == 0 ) return;

		_idleClip = seqs.Get( "gravity_cannon_idle_hum" )?.Name
			?? seqs.Get( "gravity_cannon_idle_static" )?.Name;
		_fireClip = seqs.Get( "gravity_cannon_fireA" )?.Name
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "fire", StringComparison.OrdinalIgnoreCase ) )?.Name;

		var choices = new List<(string, bool)>();
		if ( !string.IsNullOrEmpty( _idleClip ) ) choices.Add( (_idleClip, true) );
		if ( !string.IsNullOrEmpty( _fireClip ) ) choices.Add( (_fireClip, false) );
		if ( choices.Count == 0 ) return;

		_anim = new AnimationPlayer();
		_anim.Ensure( _renderer, choices, _idleClip ?? _fireClip );
	}

	protected override void OnUpdate()
	{
		EnsureAnim();
		if ( _anim is null ) return;
		if ( _anim.Finished && !string.IsNullOrEmpty( _idleClip ) && _anim.Current != _idleClip )
			_anim.Play( _idleClip );
		_anim.Tick();
	}

	private Vector3 ResolveTargetLocation()
	{
		if ( LandingLocation != Vector3.Zero )
			return LandingLocation;

		// Standalone spawned Gravity Cannon: auto-pair with a receiving cannon in front if one exists, otherwise launch forward!
		var fwd = WorldRotation.Forward.WithZ( 0 );
		fwd = fwd.LengthSquared > 0.01f ? fwd.Normal : Vector3.Forward;

		ApexGravityCannon bestReceiver = null;
		var bestScore = float.MaxValue;
		foreach ( var other in Scene.GetAllComponents<ApexGravityCannon>() )
		{
			if ( other == this || !other.IsValid() ) continue;
			var delta = other.WorldPosition - WorldPosition;
			var dist = delta.WithZ( 0 ).Length;
			if ( dist < 350f || dist > 9000f ) continue;
			var dot = Vector3.Dot( fwd, delta.WithZ( 0 ) / dist );
			if ( dot < 0.72f ) continue;
			var score = dist * (1.25f - dot);
			if ( score < bestScore )
			{
				bestScore = score;
				bestReceiver = other;
			}
		}

		if ( bestReceiver is not null )
			return bestReceiver.WorldPosition;

		var target = WorldPosition + fwd * MathF.Max( 600f, DefaultLaunchRange );
		var ground = Scene.Trace.Ray( target + Vector3.Up * 1200f, target - Vector3.Up * 1600f )
			.WithoutTags( "player", "trigger" ).Run();
		if ( ground.Hit )
			target.z = ground.HitPosition.z;
		return target;
	}

	protected override void OnFixedUpdate()
	{
		if ( _charging )
		{
			var frac = Math.Clamp( (float)_chargeTimer / MathF.Max( 0.1f, ChargeDelay ), 0f, 1f );
			if ( _chargeLight.IsValid() )
				_chargeLight.LightColor = new Color( 0.35f, 0.85f, 1.0f ) * (2.0f + frac * 14.0f);

			if ( _chargeTimer >= ChargeDelay )
				FireCannon();
			return;
		}

		if ( _chargeLight.IsValid() )
			_chargeLight.LightColor = new Color( 0.2f, 0.72f, 1.0f ) * 1.4f;

		if ( _cooldown < 2.0f ) return;

		// Detect any player or Trident standing in the Gravity Cannon launch bowl!
		var occupied = false;
		foreach ( var p in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !p.IsValid() || p.IsProxy ) continue;
			if ( IsInsidePad( p.WorldPosition ) ) { occupied = true; break; }
		}
		if ( !occupied )
		{
			foreach ( var v in ApexSceneCache.GetTridents( Scene ) )
			{
				if ( !v.IsValid() ) continue;
				if ( IsInsidePad( v.WorldPosition, extraRadius: 65f ) ) { occupied = true; break; }
			}
		}

		if ( occupied )
			StartCharge();
	}

	private bool IsInsidePad( Vector3 pos, float extraRadius = 0f )
	{
		var d = pos - WorldPosition;
		var r = TriggerRadius + extraRadius;
		return d.WithZ( 0 ).LengthSquared <= r * r && d.z is >= -140f and <= 190f;
	}

	private void StartCharge()
	{
		_charging = true;
		_chargeTimer = 0;

		if ( _chargeVfx.IsValid() ) _chargeVfx.Destroy();
		_chargeVfx = new GameObject( GameObject, true, "grav_cannon_charge_fx" );
		_chargeVfx.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_chargeVfx.LocalPosition = Vector3.Up * 24f;
		var vfx = _chargeVfx.AddComponent<ApexVfxPlayer>();
		vfx.EffectName = "P_toy_gravity_cannon_charge";
		vfx.Loop = false;

		ApexMilesPlayer.PlayAt( "GravityCannon_Charge", WorldPosition, 1.0f );
	}

	private void FireCannon()
	{
		_charging = false;
		_cooldown = 0;
		if ( _chargeVfx.IsValid() ) _chargeVfx.Destroy();

		var launchVel = SolveBallisticVelocity( WorldPosition, ResolveTargetLocation(), Gravity );
		if ( !string.IsNullOrEmpty( _fireClip ) )
			_anim?.Play( _fireClip, restart: true );

		// Launch all players in the launch bowl (skipping Trident occupants — they launch with their Trident!)
		var launchedTridents = new HashSet<ApexTridentVehicle>();
		foreach ( var v in ApexSceneCache.GetTridents( Scene ) )
		{
			if ( !v.IsValid() || !IsInsidePad( v.WorldPosition, extraRadius: 85f ) ) continue;
			v.Launch( launchVel, playPadFx: false );
			launchedTridents.Add( v );
		}

		foreach ( var p in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !p.IsValid() || p.IsProxy ) continue;
			if ( launchedTridents.Any( v => v.IsOccupant( p ) ) ) continue;
			if ( !IsInsidePad( p.WorldPosition, extraRadius: 35f ) ) continue;

			// Center players gently inside the open launch channel on standalone cannons so they never clip the side arms.
			if ( Components.GetInDescendantsOrSelf<ModelCollider>().IsValid() )
			{
				var lp = WorldTransform.PointToLocal( p.WorldPosition );
				lp.x = Math.Clamp( lp.x, -45f, 15f );
				lp.y = Math.Clamp( lp.y, -12f, 12f );
				lp.z = MathF.Max( lp.z, 20f );
				p.WorldPosition = WorldTransform.PointToWorld( lp );
			}

			LaunchPlayer( p, launchVel, liftOffset: 28f );

			// Add smooth airborne wind/air-control state until landing
			var air = p.Components.GetOrCreate<ApexGravityFlightState>();
			air.Begin( launchVel, allowAirControl: true );
			ApexMilesPlayer.Play( "GravityCannon_Launch", p.GameObject, world: false, volume: 1.0f );
		}

		ApexMilesPlayer.PlayAt( "GravityCannon_Launch", WorldPosition, 1.0f );
		ApexEffects.SpawnExplosion( Scene, WorldPosition + Vector3.Up * 32f, new Color( 0.35f, 0.85f, 1.0f ), 240f, 0.35f );
	}

	/// <summary>
	/// Reliably launches a <see cref="PlayerController"/> from either grounded walking/standing OR midair states.
	/// Prevents <see cref="PlayerController"/>'s ground-snapping and ground friction from canceling the launch impulse.
	/// </summary>
	public static void LaunchPlayer( PlayerController player, Vector3 launchVel, float liftOffset = 14f )
	{
		if ( !player.IsValid() ) return;
		player.PreventGrounding( 0.25f );
		player.GroundObject = null;
		if ( liftOffset > 0f )
			player.WorldPosition += Vector3.Up * liftOffset;
		if ( player.Body.IsValid() )
			player.Body.Velocity = Vector3.Zero;
		player.Jump( launchVel );
		if ( player.Body.IsValid() )
			player.Body.Velocity = launchVel;
	}

	/// <summary>
	/// Computes the exact parabolic initial velocity from <paramref name="start"/> to <paramref name="target"/>
	/// under gravity <paramref name="g"/>, peaking cleanly above both endpoints (authentic Storm Point high arc!).
	/// </summary>
	public static Vector3 SolveBallisticVelocity( Vector3 start, Vector3 target, float g )
	{
		var delta = target - start;
		var horiz = delta.WithZ( 0 );
		var horizDist = MathF.Max( 120f, horiz.Length );
		var horizDir = horiz.LengthSquared > 1f ? horiz / horizDist : Vector3.Forward;

		// Choose apex height comfortably above the higher of start/target (proportional to distance, like Apex's ~55° launch!).
		var apexHeight = MathF.Max( start.z, target.z ) + Math.Clamp( horizDist * 0.28f, 450f, 3400f );
		var rise = MathF.Max( 120f, apexHeight - start.z );
		var drop = MathF.Max( 120f, apexHeight - target.z );

		var vz = MathF.Sqrt( 2f * g * rise );
		var tUp = vz / g;
		var tDown = MathF.Sqrt( 2f * drop / g );
		var totalTime = MathF.Max( 0.6f, tUp + tDown );
		var vh = horizDist / totalTime;
		return horizDir * vh + Vector3.Up * vz;
	}
}

/// <summary>
/// Generic Apex Legends vertical/horizontal air launcher (<c>script_skydive_launcher</c> on E-District,
/// World's Edge, Storm Point, and Kings Canyon, matching <c>sh_skydive_launchers.gnut</c>).
/// </summary>
[Title( "Apex Skydive Launcher" ), Category( "Source 1" )]
public sealed class ApexSkydiveLauncher : Component
{
	[Property] public Vector3 LaunchDirection { get; set; } = Vector3.Up;
	[Property] public bool UseLocalDirection { get; set; }
	[Property] public float LaunchVelocity { get; set; } = 1075f;
	[Property] public Vector3 TriggerCenterOffset { get; set; }
	[Property] public float TriggerRadius { get; set; } = 56f;
	/// <summary>Optional local-space AABB trigger (used by oriented ramps like the Horizontal Gravity Launcher).</summary>
	[Property] public Vector3 TriggerBoxMins { get; set; }
	[Property] public Vector3 TriggerBoxMaxs { get; set; }
	[Property] public bool GrantDoubleJump { get; set; }
	[Property] public string LaunchSound { get; set; } = "District_GravityMini_LaunchPad_Vertical_3p";
	[Property] public string LaunchEffect { get; set; } = "P_ziprails_launcher_engage";

	private readonly Dictionary<Guid, TimeSince> _cooldowns = [];
	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private string _idleClip;
	private string _fireClip;
	private bool _clipsChecked;

	private void EnsureAnim()
	{
		if ( _clipsChecked ) return;
		_renderer ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_renderer.IsValid() || _renderer.Model is not { IsValid: true, IsError: false } mdl )
			return;
		_clipsChecked = true;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs.All.Count == 0 ) return;

		_idleClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "static", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_fireClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "fire", StringComparison.OrdinalIgnoreCase ) )?.Name;
		if ( string.IsNullOrEmpty( _fireClip ) ) return;

		var choices = new List<(string, bool)>();
		if ( !string.IsNullOrEmpty( _idleClip ) ) choices.Add( (_idleClip, true) );
		choices.Add( (_fireClip, false) );
		_anim = new AnimationPlayer();
		_anim.Ensure( _renderer, choices, _idleClip ?? _fireClip );
	}

	protected override void OnUpdate()
	{
		EnsureAnim();
		if ( _anim is null ) return;
		if ( _anim.Finished && !string.IsNullOrEmpty( _idleClip ) && _anim.Current != _idleClip )
			_anim.Play( _idleClip );
		_anim.Tick();
	}

	private Vector3 ComputeLaunchVelocity()
	{
		var baseDir = LaunchDirection.LengthSquared > 0.01f ? LaunchDirection.Normal : Vector3.Up;
		var dir = UseLocalDirection ? (WorldRotation * baseDir).Normal : baseDir;
		return dir * LaunchVelocity;
	}

	private void TriggerLaunchFx()
	{
		if ( !string.IsNullOrEmpty( _fireClip ) )
			_anim?.Play( _fireClip, restart: true );
		if ( !string.IsNullOrEmpty( LaunchSound ) )
			ApexMilesPlayer.PlayAt( LaunchSound, WorldPosition, 0.95f );
		if ( !string.IsNullOrEmpty( LaunchEffect ) )
		{
			var fx = new GameObject( Scene, true, "launcher_fx" );
			fx.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			fx.WorldPosition = WorldPosition;
			var vp = fx.AddComponent<ApexVfxPlayer>();
			vp.EffectName = LaunchEffect;
			vp.Loop = false;
		}
	}

	private bool IsInsideTrigger( Vector3 worldPos, Vector3 triggerPos, float expand = 0f, float minZ = -48f, float maxZ = 96f )
	{
		if ( (TriggerBoxMaxs - TriggerBoxMins).LengthSquared > 1f )
		{
			var local = WorldTransform.PointToLocal( worldPos );
			return local.x >= TriggerBoxMins.x - expand && local.x <= TriggerBoxMaxs.x + expand
				&& local.y >= TriggerBoxMins.y - expand && local.y <= TriggerBoxMaxs.y + expand
				&& local.z >= TriggerBoxMins.z - expand * 0.35f && local.z <= TriggerBoxMaxs.z + expand;
		}

		var d = worldPos - triggerPos;
		var r = TriggerRadius + expand;
		return d.WithZ( 0 ).LengthSquared <= r * r && d.z >= minZ && d.z <= maxZ;
	}

	protected override void OnFixedUpdate()
	{
		var launchVel = ComputeLaunchVelocity();
		var triggerPos = TriggerCenterOffset.LengthSquared > 1e-4f
			? WorldTransform.PointToWorld( TriggerCenterOffset )
			: WorldPosition;

		foreach ( var v in ApexSceneCache.GetTridents( Scene ) )
		{
			if ( !v.IsValid() ) continue;
			if ( _cooldowns.TryGetValue( v.GameObject.Id, out var cd ) && cd < 0.85f ) continue;
			if ( !IsInsideTrigger( v.WorldPosition, triggerPos, expand: 56f, minZ: -48f, maxZ: 110f ) ) continue;
			_cooldowns[v.GameObject.Id] = 0;
			v.Launch( launchVel, playPadFx: false );
			TriggerLaunchFx();
		}

		foreach ( var p in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !p.IsValid() || p.IsProxy ) continue;
			if ( _cooldowns.TryGetValue( p.GameObject.Id, out var cd ) && cd < 0.75f ) continue;

			if ( !IsInsideTrigger( p.WorldPosition, triggerPos, expand: 0f, minZ: -48f, maxZ: 96f ) )
				continue;

			_cooldowns[p.GameObject.Id] = 0;
			ApexGravityCannon.LaunchPlayer( p, launchVel, liftOffset: 24f );

			if ( GrantDoubleJump )
				p.Components.GetOrCreate<ApexJumpPadAirState>().Grant();
			p.Components.GetOrCreate<ApexGravityFlightState>().Begin( launchVel, allowAirControl: true );
			TriggerLaunchFx();
		}
	}
}

/// <summary>Smooth midair air-control &amp; soft landing feel after launching from a Gravity Cannon or Map Launcher.</summary>
[Hide]
internal sealed class ApexGravityFlightState : Component
{
	private PlayerController _player;
	private bool _active;
	private bool _allowControl;
	private TimeSince _launched;

	public void Begin( Vector3 initialVel, bool allowAirControl )
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		_active = true;
		_allowControl = allowAirControl;
		_launched = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !_active || !_player.IsValid() || !_player.Body.IsValid() ) { _active = false; return; }
		if ( _launched > 0.35f && _player.IsOnGround )
		{
			_active = false;
			return;
		}
		if ( _launched > 12f ) { _active = false; return; }

		if ( _allowControl )
		{
			var wish = Vector3.Zero;
			var fwd = _player.EyeTransform.Forward.WithZ( 0 ).Normal;
			var right = _player.EyeTransform.Right.WithZ( 0 ).Normal;
			if ( Input.Down( "forward" ) ) wish += fwd;
			if ( Input.Down( "backward" ) ) wish -= fwd;
			if ( Input.Down( "right" ) ) wish += right;
			if ( Input.Down( "left" ) ) wish -= right;
			if ( wish.LengthSquared > 0.01f )
				_player.Body.Velocity += wish.Normal * (280f * Time.Delta);
		}
	}
}

/// <summary>
/// Authentic Apex Legends Octane Jump Pad midair double-jump component (matching <c>sh_jump_pads.gnut</c>).
/// Works cleanly even when custom Apex wall-climb/slide movement is disabled in the menu!
/// </summary>
[Hide]
internal sealed class ApexJumpPadAirState : Component
{
	private PlayerController _player;
	private bool _hasDoubleJump;
	private TimeSince _granted;

	public void Grant()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		_hasDoubleJump = true;
		_granted = 0;
	}

	protected override void OnUpdate()
	{
		if ( !_hasDoubleJump || !_player.IsValid() ) return;
		if ( _granted > 0.25f && _player.IsOnGround )
		{
			_hasDoubleJump = false;
			return;
		}
		if ( _granted < 0.18f ) return;

		if ( Input.Pressed( "jump" ) && _player.Body.IsValid() )
		{
			_hasDoubleJump = false;
			var fwd = _player.EyeTransform.Forward.WithZ( 0 ).Normal;
			var right = _player.EyeTransform.Right.WithZ( 0 ).Normal;
			var wish = Vector3.Zero;
			if ( Input.Down( "forward" ) ) wish += fwd;
			if ( Input.Down( "backward" ) ) wish -= fwd;
			if ( Input.Down( "right" ) ) wish += right;
			if ( Input.Down( "left" ) ) wish -= right;

			var curHoriz = _player.Body.Velocity.WithZ( 0 );
			var dir = wish.LengthSquared > 0.01f
				? wish.Normal
				: (curHoriz.LengthSquared > 400f ? curHoriz.Normal : fwd);
			var speed = MathF.Max( 560f, MathF.Min( curHoriz.Length, 820f ) );
			ApexGravityCannon.LaunchPlayer( _player, dir * speed + Vector3.Up * 440f, liftOffset: 0f );

			ApexMilesPlayer.Play( "JumpPad_Upgraded_TripleJump_1P", _player.GameObject, world: false, volume: 0.95f );
			var fx = new GameObject( Scene, true, "jumppad_doublejump_fx" );
			fx.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			fx.WorldPosition = _player.WorldPosition;
			var vp = fx.AddComponent<ApexVfxPlayer>();
			vp.EffectName = "P_LU_Octane_doubleJump";
			vp.Loop = false;
		}
	}
}
