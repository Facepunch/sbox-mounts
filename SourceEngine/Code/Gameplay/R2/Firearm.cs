using System;

namespace Source1.R2;

/// <summary>
/// The parts of a Titanfall 2 gun read from its script at runtime: aiming down the sights (attack2 held), spread by stance and
/// its per-shot kick, the view kick springs, bolts, the EVA-8's blast, the Devotion's spin-up and the RUI crosshair.
/// </summary>
public sealed partial class Firearm : PlayerController.IEvents
{
	/// <summary>Titanfall's zoom_fov values are degrees on its default 70 degree lens ("26.26 //3x zoom").</summary>
	const float DefaultFov = 70;

	WeaponScriptData Script => Setup.Data as WeaponScriptData;
	bool LocalPlayer => HasOwner && !NpcControlled && !Owner.IsProxy;

	float _zoom;
	float _spread = -1;
	float _kick;
	TimeSince _sinceKick;
	float _spin;
	float _lookScale = 1;
	bool _aiming;
	float _crouch;
	SourceViewModel _countersOn;

	/// <summary>How far the gun is aimed down its sights, eased.</summary>
	internal float Aim => _zoom * _zoom * (3 - 2 * _zoom);

	/// <summary>weapon_is_firing: the weapon's firing state, a shot within its refire time.</summary>
	internal bool Firing => TimeSinceShoot < Math.Max( PrimaryDelay, 0.05f ) + 0.05f;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Script is { } held && IsHeld ) Regenerate( held );
		if ( !LocalPlayer || Script is not { } script || !IsActive )
		{
			ResetAim();
			return;
		}

		var wants = script.ZoomFov > 0 && Input.Down( "attack2" ) && !IsReloading && !IsDeploying;
		if ( wants != _aiming )
		{
			_aiming = wants;
			if ( script.SoundKeys?.GetValueOrDefault( wants ? "sound_zoom_in" : "sound_zoom_out" ) is { Length: > 0 } zoom )
				MilesPlayer.Play( zoom, GameObject, world: false );
		}
		var time = wants ? script.ZoomTimeIn : script.ZoomTimeOut;
		_zoom = time > 0 ? Math.Clamp( _zoom + (wants ? Time.Delta : -Time.Delta) / time, 0, 1 ) : wants ? 1 : 0;
		if ( WeaponModel is WeaponViewModel view )
		{
			view.AdsFraction = Aim;
			view.MoveSpeed = Owner.IsValid() ? Owner.Velocity.WithZ( 0 ).Length : 0;
			var (crouched, _, _, sprinting) = Stance();
			_crouch = Math.Clamp( _crouch + (crouched ? Time.Delta : -Time.Delta) / 0.25f, 0, 1 );
			view.CrouchFraction = _crouch;
			// Shooting or aiming brings the gun up out of the sprint; it goes back down once neither has happened for a moment.
			view.Sprinting = sprinting && _zoom <= 0 && !IsReloading && _sinceKick > 0.5f;
			view.SprintCycleTime = script.SprintCycleTime;
			UpdateSprintView( sprinting );
			// Retried until the viewmodel's own model has loaded: a gun being drawn can still be showing nothing or a placeholder.
			if ( _countersOn != view && view.Renderer?.SceneModel.IsValid() == true && AmmoCounter.Build( view, this, script.AmmoCounters, ContentMount ) )
				_countersOn = view;
			// The scope view only once fully aimed down the sights.
			UpdateScope( view, script, _zoom >= 1 );
		}
		SetMoveSpeed( MathX.Lerp( 1, script.AdsMoveSpeed, _zoom ) );

		// The cone settles towards the stance's own; the crosshair would jump on landing otherwise.
		var target = StanceSpread( script );
		_spread = _spread < 0 ? target : MathX.Lerp( _spread, target, 1 - MathF.Exp( -12 * Time.Delta ) );
		UpdateKick( script, Time.Delta );
		UpdatePunch();
		UpdateSmartAmmo( script );
	}

	protected override void OnHolstered()
	{
		ResetAim();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		ResetAim();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ResetAim();
		base.OnDestroy();
	}

	void ResetAim()
	{
		_zoom = 0;
		_aiming = false;
		_lookScale = 1;
		_sprintView = 0;
		_sprintViewOn = false;
		_kickOffset = _kickVelocity = default;
		_punchAngle = _punchVelocity = default;
		ClearSmartAmmo();
		if ( WeaponModel is WeaponViewModel view )
		{
			view.AdsFraction = 0;
			view.Sprinting = false;
			if ( Script is { } script ) UpdateScope( view, script, false );
		}
		SetMoveSpeed( 1 );
	}

	(float Walk, float Run, float Ducked)? _speeds;
	PlayerController _slowed;

	/// <summary>ads_move_speed_scale slows the player while aimed; their own speeds come back when the aim does.</summary>
	void SetMoveSpeed( float scale )
	{
		if ( scale >= 1 )
		{
			if ( _speeds is { } speeds && _slowed.IsValid() )
				(_slowed.WalkSpeed, _slowed.RunSpeed, _slowed.DuckedSpeed) = speeds;
			_speeds = null;
			_slowed = null;
			return;
		}
		var player = Owner;
		if ( !player.IsValid() ) return;
		if ( _speeds is null || _slowed != player )
		{
			SetMoveSpeed( 1 );
			_slowed = player;
			_speeds = (player.WalkSpeed, player.RunSpeed, player.DuckedSpeed);
		}
		var (walk, run, ducked) = _speeds.Value;
		(player.WalkSpeed, player.RunSpeed, player.DuckedSpeed) = (walk * scale, run * scale, ducked * scale);
	}

	readonly ViewModelSway _sway = new();
	global::Transform _swayOffset = global::Transform.Zero;
	float _swayFrame = -1;

	/// <summary>Titanfall's guns sway and bob by their own scripts (<see cref="ViewModelSway"/>) in place of the shared motion.</summary>
	internal override ViewModelMotion.Settings MotionSettings => Script?.Sway is null ? base.MotionSettings : base.MotionSettings with { BobCycle = 0, SwayDelay = 0 };

	internal override global::Transform ViewModelOffset( SourceViewModel model )
	{
		if ( Script is not { Sway: { } hip, SwayZoomed: { } zoomed } script || Owner is not { } player || model.Renderer is not { } renderer )
			return global::Transform.Zero;
		if ( _swayFrame == Time.Now ) return _swayOffset;
		_swayFrame = Time.Now;
		var dt = Time.Delta;
		var zoom = Aim;
		_sway.Update( hip, zoomed, script.SwayEnableZoomed, dt, player.Velocity, player.EyeAngles, player.IsOnGround, zoom );
		global::Transform? Attachment( string name ) => string.IsNullOrEmpty( name ) || renderer.GetAttachment( name ) is not { } world ? null : model.WorldTransform.ToLocal( world );
		var pivot = _sway.Pivot( hip, zoomed, zoom > 0 && script.SwayEnableZoomed, dt, Attachment( hip.Attach ), Attachment( zoomed.Attach ) );
		_swayOffset = _sway.Offset( pivot );
		// The R-101 lowers its gun 0.85 aimed so its AOG, which sits higher than the R-201's sights, meets the eye.
		_swayOffset.Position += Vector3.Lerp( script.ViewModelOffsetHip, script.ViewModelOffsetAds, zoom );
		return _swayOffset;
	}

	(bool Crouched, bool Air, bool Moving, bool Sprinting) Stance()
	{
		var player = Owner;
		if ( !player.IsValid() ) return default;
		var moving = player.Velocity.WithZ( 0 ).Length > 40;
		// The player's walk is Titanfall's run, their run its sprint, which only goes forward and on the ground.
		var running = player.RunByDefault != Input.Down( player.AltMoveButton );
		var sprinting = moving && running && player.IsOnGround && !player.IsDucking && Input.AnalogMove.x > 0;
		return (player.IsDucking, !player.IsOnGround, moving, sprinting);
	}

	float StanceSpread( WeaponScriptData script )
	{
		var (crouched, air, moving, sprinting) = Stance();
		var spread = script.Spreads.At( crouched, air, _zoom );
		if ( !crouched && !air && moving )
			spread = MathX.Lerp( sprinting ? script.SpreadSprint : script.SpreadRun, script.Spreads.StandAds, _zoom );
		return spread;
	}

	float Kick => NpcControlled ? 0 : Math.Max( 0, _kick - Math.Max( 0, _sinceKick - SpreadDecayDelay ) * SpreadDecayRate );

	/// <summary>
	/// Players fire the stance's cone plus the shots' kick; NPCs fire the base cone at their proficiency's scale. Script data
	/// read before these keys were (a hotloaded editor's, until it remounts) has no crosshair and keeps the base cone too.
	/// </summary>
	public override Vector2 CurrentSpread => NpcControlled || !HasOwner || Script is not { Crosshair: not null } || _spread < 0
		? base.CurrentSpread : new Vector2( _spread + Kick );

	/// <summary>The Double Take spends two rounds a shot and needs both.</summary>
	public override bool HasPrimaryAmmo() => base.HasPrimaryAmmo() && (!IsHeld || !UsesPrimaryClip || Clip1 >= (Script?.AmmoPerShot ?? 1));

	float _regen;
	/// <summary>Since this peer last saw the gun fire: every peer plays each shot's effects, so the host times a client's gun too.</summary>
	TimeSince _sinceFired;

	/// <summary>regen_ammo_refill_*: the L-STAR's clip refills once it rests, unless it burned out empty and needs its lens changed.</summary>
	void Regenerate( WeaponScriptData script )
	{
		if ( script.RegenRate <= 0 || !Networking.IsHost || !UsesPrimaryClip || Clip1 <= 0 || Clip1 >= ClipMaxSize
			|| IsReloading || _sinceFired < script.RegenDelay )
		{
			_regen = 0;
			return;
		}
		_regen += script.RegenRate * Time.Delta;
		var rounds = (int)_regen;
		if ( rounds <= 0 ) return;
		_regen -= rounds;
		Clip1 = Math.Min( ClipMaxSize, Clip1 + rounds );
	}

	internal override bool ShouldPlayIdle => !UsesPrimaryClip || IncrementalReloading || !(Input.Down( "attack1" ) || Input.Down( "reload" ));

	protected override void Think()
	{
		// fire_rate_max: the Devotion spins up while its trigger is held, and back down over the cooldown when it isn't.
		if ( Script is { FireRateMax: > 0, CycleTime: { } cycle } script )
		{
			var firing = Input.Down( "attack1" ) && HasPrimaryAmmo() && !IsReloading;
			_spin = firing ? Math.Min( 1, _spin + Time.Delta / Math.Max( script.FireRateSpeedup, 0.01f ) )
				: script.FireRateCooldown > 0 ? Math.Max( 0, _spin - Time.Delta / script.FireRateCooldown ) : 0;
			PrimaryDelay = 1 / MathX.Lerp( 1 / cycle, script.FireRateMax, _spin );
		}
		if ( Script is { SmartAmmo: not null } smart ) PullSmartTrigger( smart );
		base.Think();
	}

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var script = Script;
		if ( script is { AmmoPerShot: > 1 } && IsHeld && UsesPrimaryClip && Clip1 > 0 )
			TakePrimaryAmmo( Math.Min( script.AmmoPerShot - 1, Clip1 ) );

		SceneTraceResult[] hits;
		if ( script is { Blasts: > 0 } ) hits = Blast( script, spread );
		else if ( script is { BoltSpeed: > 0 } )
		{
			FireBolts( script, count, spread );
			// No hit yet: the shot's effects are its muzzle flash and sound, the bolts make their own impacts.
			hits = new SceneTraceResult[count];
		}
		else hits = SmartShot() ?? Bullets( count, spread );

		if ( !NpcControlled && HasOwner && script is not null )
		{
			var (crouched, air, _, _) = Stance();
			_kick = Math.Min( script.SpreadMaxKicks.At( crouched, air, _zoom ), Kick + script.SpreadKicks.At( crouched, air, _zoom ) );
			_sinceKick = 0;
			KickView( script );
		}
		return hits;
	}

	float Headshot( in SceneTraceResult hit ) => hit.Hitbox?.Tags?.Has( DamageTags.Headshot ) == true && Script is { HeadshotScale: > 0 } script ? script.HeadshotScale : 1;

	SceneTraceResult[] Bullets( int count, Vector2 spread )
	{
		var hits = new SceneTraceResult[count];
		var aim = AimRay;
		for ( var i = 0; i < count; i++ )
		{
			var ray = aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) };
			var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
			hits[i] = hit;
			if ( hit.Hit )
				ShootBullet( hit, Ballistics.Damage * Falloff( hit.Distance ) * Headshot( hit ), Ballistics.Force );
		}
		return hits;
	}

	/// <summary>
	/// ShotgunBlast: every target with a hitbox in a cone of half the spread (a tenth wider to find them), out to the far damage
	/// distance, takes one blast at its distance, the closest first, up to eight; one seen only by its body's centre counts as
	/// 130 units further. The blasts left over fly as tracers.
	/// </summary>
	SceneTraceResult[] Blast( WeaponScriptData script, Vector2 spread )
	{
		var aim = AimRay;
		var cone = spread.x * 0.5f * 1.1f;
		var range = Math.Max( FarDistance, VeryFarDistance ) is > 0 and var far ? far : Ballistics.Range;
		var shooter = AimIgnoreRoot?.Root;
		var found = new List<(SceneTraceResult Hit, float Distance)>();
		var targets = Scene.FindInPhysics( new Sphere( aim.Position, range ) )
			.Select( x => x.Components.GetInAncestorsOrSelf<Component.IDamageable>() as Component )
			.Where( x => x.IsValid() && x.GameObject.Root != shooter )
			.Select( x => x.GameObject ).Distinct();
		foreach ( var target in targets )
		{
			var bounds = target.GetBounds();
			var along = Math.Max( 0, Vector3.Dot( bounds.Center - aim.Position, aim.Forward ) );
			var nearest = bounds.ClosestPoint( aim.Position + aim.Forward * along );
			if ( Degrees( aim.Forward, nearest - aim.Position ) > cone ) continue;
			foreach ( var (point, penalty) in new[] { (nearest, 0f), (bounds.Center, 130f) } )
			{
				var to = point - aim.Position;
				var hit = BulletTrace( new Ray( aim.Position, to.Normal ), to.Length + 16, 0 ).Run();
				if ( !hit.Hit || !hit.GameObject.IsValid() || !hit.GameObject.IsDescendant( target ) && hit.GameObject != target ) continue;
				found.Add( (hit, hit.Distance + penalty) );
				break;
			}
		}

		var hits = new List<SceneTraceResult>();
		foreach ( var (hit, distance) in found.OrderBy( x => x.Distance ).Take( script.Blasts ) )
		{
			ShootBullet( hit, Ballistics.Damage * Falloff( distance ) * Headshot( hit ), Ballistics.Force );
			hits.Add( hit );
		}
		for ( var i = hits.Count; i < Math.Min( script.Blasts, 16 ); i++ )
			hits.Add( BulletTrace( aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) }, Ballistics.Range, 0 ).Run() );
		return [.. hits];
	}

	static float Degrees( Vector3 a, Vector3 b ) => b.IsNearlyZero() ? 0 : MathF.Acos( Math.Clamp( Vector3.Dot( a.Normal, b.Normal ), -1, 1 ) ).RadianToDegree();

	/// <summary>
	/// FireWeaponBolt along the spread aim; a fan offsets each bolt up and right by its spreadFrac, which narrows as the gun is
	/// aimed. Bolts start at the eye, as the game's do, and their trail at the muzzle.
	/// </summary>
	void FireBolts( WeaponScriptData script, int count, Vector2 spread )
	{
		var aim = AimRay;
		var direction = aim.Forward.WithAimCone( spread.x, spread.y );
		var basis = Rotation.LookAt( direction );
		var zoom = NpcControlled ? script.NpcZoomFraction : _zoom;
		var fraction = MathX.Lerp( script.BoltSpreadFraction.x, script.BoltSpreadFraction.y, zoom );
		var velocities = new Vector3[count];
		var lifetimes = new float[count];
		for ( var i = 0; i < count; i++ )
		{
			var offset = i < script.BoltOffsets.Length ? script.BoltOffsets[i] : Vector2.Zero;
			velocities[i] = (direction + basis.Up * offset.x * fraction + basis.Right * offset.y * fraction).Normal * script.BoltSpeed;
			lifetimes[i] = script.BoltLifetime.x > 0 ? Random.Shared.Float( script.BoltLifetime.x, script.BoltLifetime.y ) : Bolt.MaxLifetime;
			if ( !NpcControlled && zoom > 0.8f ) lifetimes[i] *= 1.25f;
		}
		SpawnBolts( aim.Position, velocities, lifetimes );
	}

	/// <summary>
	/// Every peer flies the volley's bolts, trailing from the gun as it sees it, and plays their impacts. Only the shooter's own
	/// bolts deal damage: an owner claims its hits to the host as bullets do, and the host deals an NPC's.
	/// </summary>
	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void SpawnBolts( Vector3 start, Vector3[] velocities, float[] lifetimes )
	{
		if ( Script is not { } script || velocities is null || lifetimes is null ) return;
		var shooter = Rpc.Caller == Connection.Local;
		var muzzle = WeaponModel.IsValid() ? WeaponModel.GetTracerOrigin().Position : start;
		var color = script.BoltTrail switch
		{
			{ } trail when trail.Contains( "lstar", StringComparison.OrdinalIgnoreCase ) => new Color( 1, 0.3f, 0.15f ),
			{ } trail when trail.Contains( "mastiff", StringComparison.OrdinalIgnoreCase ) => new Color( 1, 0.55f, 0.2f ),
			{ } trail when trail.Contains( "doubletake", StringComparison.OrdinalIgnoreCase ) => new Color( 0.65f, 0.8f, 1 ),
			_ => new Color( 1, 0.9f, 0.7f ),
		};
		for ( var i = 0; i < Math.Min( velocities.Length, lifetimes.Length ); i++ )
		{
			var go = new GameObject( true, "Titanfall bolt" ) { NetworkMode = NetworkMode.Never };
			go.WorldPosition = start;
			var bolt = go.AddComponent<Bolt>();
			bolt.Weapon = this;
			bolt.Shooter = shooter;
			bolt.Velocity = velocities[i];
			bolt.GravityScale = script.BoltGravity;
			bolt.Lifetime = lifetimes[i];
			bolt.HitSize = script.BoltHitSize;
			bolt.TrailStart = muzzle;
			bolt.Color = color;
			bolt.Trail = script.BoltTrail;
			bolt.ReducedEffects = Array.IndexOf( script.BoltReduced, i ) >= 0;
		}
	}

	/// <summary>A bolt's segment: the world and hitboxes along it, and characters' hitboxes within its grown hit size.</summary>
	internal SceneTraceResult TraceBolt( Vector3 start, Vector3 end, float size )
	{
		var to = end - start;
		var ray = new Ray( start, to.Normal );
		var hit = BulletTrace( ray, to.Length, 0 ).Run();
		if ( size <= 0 ) return hit;
		var near = BulletTrace( ray, hit.Hit ? hit.Distance : to.Length, size ).Run();
		return near.Hit && near.Hitbox is not null ? near : hit;
	}

	/// <summary>The bolt's damage at the distance it flew, as CalcWeaponDamage gives it (the shooter's bolt only), and its impact.</summary>
	internal void BoltHit( SceneTraceResult hit, float distance, bool shooter )
	{
		if ( shooter ) ShootBullet( hit, Ballistics.Damage * Falloff( distance ) * Headshot( hit ), Ballistics.Force );
		OnShootImpact( new ShotEffect( hit.EndPosition, true, hit.Normal, hit.GameObject, ImpactSurface( hit ), hit.StartPosition ) );
	}
}
