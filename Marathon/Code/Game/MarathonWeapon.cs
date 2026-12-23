namespace Marathon;

/// <summary>
/// A gun from the Marathon install, playable in the sandbox: the engine's combat weapon with a
/// gear model from the game. Its stats come from <see cref="WeaponClass"/> until the model is
/// matched to a named weapon.
/// </summary>
[Title( "Marathon Weapon" ), Icon( "gps_fixed" )]
public sealed class MarathonWeapon : BaseCombatWeapon
{
	/// <summary>Size class the placeholder stats came from: Pistol, SMG, Rifle or Long.</summary>
	[Property] public string WeaponClass { get; set; }

	/// <summary>The weapon's name in Marathon, when the model is a known weapon.</summary>
	[Property] public string WeaponName { get; set; }

	/// <summary>Tag hash of the gear model, for matching it to a named weapon later.</summary>
	[Property] public string GearModel { get; set; }

	Game.ViewModelAnimator anim;
	GunRecord record;

	/// <summary>The gun's record; an unidentified model borrows the M77's.</summary>
	GunRecord Record => record ??= GunRecord.For( WeaponName ) ?? GunRecord.For( "M77 Assault Rifle" );

	/// <summary>Plays Marathon's first-person clips for this gun on the view model.</summary>
	Game.ViewModelAnimator Anim => anim ??= new Game.ViewModelAnimator( Record ) { OnCue = PlayCue };

	GunSounds sounds;
	GunSounds Sounds => sounds ??= GunSounds.For( WeaponName ) ?? GunSounds.For( "M77 Assault Rifle" );

	Audio.MarathonAudio.Playing chargeSound;
	bool charged, firing;
	RealTimeSince sinceShot = 10f;

	/// <summary>Reload, ready and handling sounds, on the frames the game's clips mark.</summary>
	void PlayCue( uint cue )
	{
		if ( !IsProxy && Audio.GunCues.Table( Sounds.Cues ).TryGetValue( cue, out uint sound ) ) Audio.MarathonAudio.Post( sound );
	}

	/// <summary>The sounds of firing: the layered shot, an accent on the first round, another when the gun falls silent.</summary>
	void PlayShot()
	{
		if ( IsProxy || !Owner.IsValid() )
		{
			Audio.MarathonAudio.Post( Sounds.Remote != 0 ? Sounds.Remote : Sounds.Shot, WorldPosition );
			return;
		}
		Audio.MarathonAudio.Post( Sounds.Shot, null, ClipMaxSize > 0 ? 100f * Clip1 / ClipMaxSize : 100f );
		if ( sinceShot > PrimaryDelay * 1.5f ) Audio.MarathonAudio.Post( Sounds.First );
		sinceShot = 0;
		firing = true;
	}

	public override void DryFire()
	{
		base.DryFire();
		Audio.MarathonAudio.Post( Sounds.Dry );
	}

	void TickSounds()
	{
		Audio.MarathonAudio.Tick();
		if ( firing && (Clip1 <= 0 || RapidFire) && sinceShot > PrimaryDelay * (Clip1 <= 0 ? 0f : 1.3f) )
		{
			firing = false;
			Audio.MarathonAudio.Post( Sounds.Last );
		}

		if ( Tuning.Mode == FireMode.Normal ) return;
		// A tap shouldn't start the charge-up sound.
		if ( charging > (Tuning.Mode == FireMode.TapOrCharge ? 0.15f : 0f) && chargeSound is null ) { chargeSound = Audio.MarathonAudio.Post( Sounds.Charge, held: true ); charged = false; }
		if ( Level >= Tuning.Levels && !charged )
		{
			charged = true;
			chargeSound?.Stop( 0.3f );
			chargeSound = Audio.MarathonAudio.Post( Sounds.Hold, held: true );
		}
		if ( charging <= 0 && chargeSound is not null ) StopCharge();
	}

	void StopCharge()
	{
		chargeSound?.Stop( 0.08f );
		chargeSound = null;
		charged = false;
	}

	protected override void OnDisabled()
	{
		StopCharge();
		EndBeam( false );
		base.OnDisabled();
	}

	/// <summary>Current first-person clip, for debugging.</summary>
	public string AnimStatus => anim?.Status ?? "none";

	protected override void OnAwake()
	{
		base.OnAwake();
		// The inventory UI shows DisplayName, which defaults to "Item".
		DisplayName = !string.IsNullOrEmpty( WeaponName ) ? WeaponName : $"{WeaponClass} {GearModel}";
	}

	GunTuning tuning;
	GunTuning Tuning => tuning ??= GunTuning.For( WeaponName );

	/// <summary>Seconds the current charge has built for.</summary>
	float charging;
	/// <summary>Levels the shot being fired was charged to; 0 for a plain one.</summary>
	int shotLevel;
	bool releaseFire;

	/// <summary>How far the current charge has built, 0 to 1.</summary>
	public float Charge => Tuning.Mode == FireMode.Normal ? 0f : Math.Clamp( charging / (Tuning.Charge + Tuning.LevelTime * (Tuning.Levels - 1)), 0f, 1f );

	/// <summary>Charge levels reached so far.</summary>
	int Level => charging < Tuning.Charge ? 0 : Tuning.LevelTime <= 0 ? 1 : Math.Min( Tuning.Levels, 1 + (int)((charging - Tuning.Charge) / Tuning.LevelTime) );

	/// <summary>0 cold to 1 hot: how far the rate of fire has moved from its first figure to its second.</summary>
	float heat;
	bool overheated;
	float baseDelay;

	protected override void Think()
	{
		base.Think();
		if ( !IsReloading && !IncrementalReloading && WeaponName is not null && WeaponCatalog.Weapons.TryGetValue( WeaponName, out var stats ) )
			ReloadTime = stats.Reload * (Clip1 <= 0 ? GunTuning.EmptyReload( WeaponName ) : 1);
		TickHeat();
		TickCharge();
		TickBattery();
		TickRecoil();
		TickSounds();
	}

	void TickCharge()
	{
		if ( Tuning.Mode == FireMode.Normal ) return;
		bool ready = HasPrimaryAmmo() && !IsReloading && !overheated;
		if ( Tuning.Mode == FireMode.Scoped )
		{
			charging = ready && Anim.Aiming && aim >= 0.95f ? charging + Time.Delta : 0;
			return;
		}

		if ( ready && Input.Down( "attack1" ) && sinceShot > PrimaryDelay ) { charging += Time.Delta; return; }
		if ( charging > 0 && ready && (Level > 0 || Tuning.Mode == FireMode.TapOrCharge) )
		{
			releaseFire = true;
			shotLevel = Level;
		}
		charging = 0;
	}

	void TickHeat()
	{
		if ( baseDelay <= 0 ) baseDelay = PrimaryDelay;
		if ( Tuning.StartRate > 0 )
		{
			bool held = Input.Down( "attack1" ) && HasPrimaryAmmo() && !IsReloading;
			heat = heat.Approach( held ? 1f : 0f, Time.Delta / (held ? Tuning.RampTime : Tuning.RampBack) );
			PrimaryDelay = 1f / MathX.Lerp( Tuning.StartRate, Tuning.EndRate, heat );
		}
		else if ( Tuning.OverheatShots > 0 )
		{
			if ( heat >= 1f ) overheated = true;
			if ( sinceShot > 0.35f ) heat = heat.Approach( 0f, Time.Delta / 1.2f );
			if ( heat <= 0 ) overheated = false;
		}
	}

	float regained;

	/// <summary>A volt battery slowly wins back charge while the gun rests, unless it was run dry.</summary>
	void TickBattery()
	{
		if ( !Tuning.Battery || Clip1 <= 0 || Clip1 >= ClipMaxSize || IsReloading || sinceShot < 2f || charging > 0 ) { regained = 0; return; }
		regained += Time.Delta * ClipMaxSize * 0.03f;
		if ( regained < 1f ) return;
		regained -= 1f;
		Clip1++;
	}

	/// <summary>How far recoil still holds the view off, to be given back.</summary>
	Angles thrown;

	void TickRecoil()
	{
		if ( IsProxy || !Owner.IsValid() || thrown == default ) return;
		var back = thrown * (1f - MathF.Exp( -Time.Delta / 0.25f ));
		thrown -= back;
		if ( MathF.Abs( thrown.pitch ) + MathF.Abs( thrown.yaw ) < 0.002f ) thrown = default;
		Owner.EyeAngles -= back;
	}

	/// <summary>Set while a shot is worked out, when tracking may bend it.</summary>
	bool shooting;

	public override void PrimaryAttack()
	{
		var plain = Ballistics;
		int level = Tuning.Mode == FireMode.Scoped ? Level : shotLevel;
		int extra = 0;
		if ( level > 0 && Tuning.ChargeDamage > 0 )
		{
			bool stepped = Tuning.Mode == FireMode.Levels;
			var hot = Ballistics;
			hot = hot with { Damage = plain.Damage * (1f + Tuning.ChargeDamage * (stepped ? level - 1 : level)) };
			if ( Tuning.Levels > 1 ) hot = hot with { SpreadBase = plain.SpreadBase * MathX.Lerp( 1f, Tuning.ChargeSpread, (level - 1f) / (Tuning.Levels - 1) ) };
			Ballistics = hot;
			extra = Tuning.ChargeRounds - 1;
		}
		shooting = true;
		try
		{
			if ( Flight is { } flight ) LaunchRounds( flight, Ballistics.Damage );
			else base.PrimaryAttack();
		}
		finally { shooting = false; Ballistics = plain; }
		if ( extra > 0 ) Clip1 = Math.Max( 0, Clip1 - extra );
		if ( Tuning.OverheatShots > 0 ) heat = Math.Min( 1f, level > 0 ? 1f : heat + 1f / Tuning.OverheatShots );
		if ( Tuning.Mode == FireMode.Scoped ) charging = 0;
		shotLevel = 0;
	}

	bool flightKnown;
	GunFlight flight;

	/// <summary>How this gun's rounds fly, or null when they hit at once.</summary>
	GunFlight Flight { get { if ( !flightKnown ) { flightKnown = true; flight = GunFlight.For( WeaponName ); } return flight; } }

	/// <summary>Damage of the rounds being launched, on whoever fires them. Everyone else only sees them.</summary>
	float? launching;

	/// <summary>
	/// The engine's own attack, with rounds that take time to arrive in place of its instant ones. A round's
	/// velocity (m/s) goes to the other players in the effect's normal, which a shot that hit nothing doesn't use.
	/// </summary>
	void LaunchRounds( GunFlight flight, float damage )
	{
		if ( IsHeld && !TakePrimaryAmmo( 1 ) ) return;
		var ray = AimRay;
		var spread = CurrentSpread;
		var shots = new ShotEffect[Math.Max( 1, Ballistics.Pellets )];
		for ( int i = 0; i < shots.Length; i++ )
		{
			var way = ray.Forward.WithAimCone( spread.x, spread.y );
			shots[i] = new ShotEffect( ray.Position + way * flight.Range * Game.GlowDrawing.Metre, false, way * flight.Speed, null, null, ray.Position, i > 0 );
		}
		TimeSinceShoot = 0;
		launching = damage;
		try { ShootEffects( shots ); }
		finally { launching = null; }
	}

	void SpawnRound( GunFlight flight, ShotEffect shot, bool grenade )
	{
		if ( Application.IsDedicatedServer && launching is null ) return;
		var go = Scene.CreateObject();
		go.Name = grenade ? "gel grenade" : "gun round";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = shot.Origin ?? GetMuzzleTransform().Position;
		var round = go.Components.Create<Game.GunRound>();
		round.Gun = this;
		round.Flight = flight;
		round.Damage = launching;
		round.Velocity = shot.Normal * Game.GlowDrawing.Metre;
		round.Muzzle = GetMuzzleTransform().Position;
		round.Grenade = grenade;
	}

	internal SceneTraceResult TraceRound( Ray ray, float distance, float radius ) => BulletTrace( ray, distance, radius ).Run();

	/// <summary>A flying round arrived. It hurts the way the engine's bullets do.</summary>
	internal void RoundHit( SceneTraceResult tr, float? damage )
	{
		if ( damage is { } d ) ShootBullet( tr, d, Ballistics.Force );
		if ( !Application.IsDedicatedServer ) ImpactEffect( tr );
	}

	bool IsDisinjector => WeaponName == Disinjector.Name;

	// The Disinjector has no aimed clips and no aimed spread in the game's files: its other button is the grenade.
	protected override bool WantsSecondaryAttack() => IsDisinjector ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();
	public override bool HasSecondaryAmmo() => IsDisinjector ? Clip1 >= Disinjector.GrenadeCost : base.HasSecondaryAmmo();

	public override void SecondaryAttack()
	{
		if ( !IsDisinjector ) { base.SecondaryAttack(); return; }
		if ( IsHeld && !TakePrimaryAmmo( Disinjector.GrenadeCost ) ) return;
		var ray = AimRay;
		SetNextFire( Disinjector.GrenadeDelay );
		TimeSinceShoot = 0;
		launching = Disinjector.GrenadeDamage;
		try { ShootEffects( new ShotEffect( ray.Position, false, ray.Forward * Disinjector.GrenadeSpeed, null, null, ray.Position, false ) ); }
		finally { launching = null; }
	}

	/// <summary>A grenade went off: the host does the hurting.</summary>
	[Rpc.Host]
	internal void GrenadeBurst( Vector3 at )
	{
		if ( !Rpc.Caller.IsHost && Rpc.Caller != Network.Owner ) return;
		if ( !IsDisinjector || at.Distance( WorldPosition ) > 400 * Game.GlowDrawing.Metre ) return;
		Game.EnemyProjectile.Blast( Scene, at, Disinjector.GrenadeRadius * Game.GlowDrawing.Metre, Disinjector.GrenadeDamage, Owner.IsValid() ? Owner.GameObject : null, GameObject );
	}

	/// <summary>Where this gun's sounds are: nowhere in particular for its own player.</summary>
	Vector3? Ear => IsProxy || !Owner.IsValid() ? WorldPosition : null;

	void EndBeam( bool heard )
	{
		if ( beam is null ) return;
		beam.Delete();
		beam = null;
		beamStart?.Stop( 0.1f );
		beamSound?.Stop( 0.1f );
		beamStart = beamSound = null;
		if ( heard ) Audio.MarathonAudio.Post( Disinjector.BeamEnd, Ear );
	}

	Audio.MarathonAudio.Playing beamStart, beamSound;
	Game.GlowDrawing beam;
	Vector3 beamEnd;
	RealTimeSince sinceBeam = 10f;

	/// <summary>The beam shows for as long as the trigger keeps it going.</summary>
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsDisinjector || Application.IsDedicatedServer ) return;
		if ( sinceBeam > PrimaryDelay * 1.25f || !IsProxy && !Input.Down( "attack1" ) && sinceBeam > 0.1f || Scene.Camera is not { } camera )
		{
			EndBeam( true );
			return;
		}
		if ( !IsProxy && Owner.IsValid() )
		{
			// Follows the view between ticks.
			var tr = TraceRound( AimRay, Disinjector.BeamRange * Game.GlowDrawing.Metre, 1 );
			beamEnd = tr.EndPosition;
		}
		if ( beam is null )
		{
			beam = new Game.GlowDrawing( Scene.SceneWorld );
			beamStart = Audio.MarathonAudio.Post( Disinjector.BeamStart, Ear, held: true );
			beamSound = Audio.MarathonAudio.Post( Disinjector.BeamLoop, Ear, held: true );
		}
		var from = GetMuzzleTransform().Position;
		beam.Begin( from, camera.WorldPosition );
		beam.Beam( from, beamEnd, Time.Now );
		beam.End();
	}

	/// <summary>Tracking projectiles end up on a target that is close enough to the sight.</summary>
	public override Ray AimRay
	{
		get
		{
			var ray = base.AimRay;
			if ( !shooting || Tuning.Tracking <= 0 || Target( ray ) is not { } target ) return ray;
			return new Ray( ray.Position, (target - ray.Position).Normal );
		}
	}

	/// <summary>The middle of the target nearest the sight inside the tracking cone, if it is in view and in range.</summary>
	Vector3? Target( Ray ray )
	{
		Vector3? best = null;
		float closest = MathF.Cos( Tuning.Tracking.DegreeToRadian() );
		foreach ( var thing in Scene.GetAllObjects( true ) )
		{
			if ( !thing.Tags.HasAny( "npc", "player" ) || thing.Parent is { } p && p.Tags.HasAny( "npc", "player" ) ) continue;
			if ( Owner.IsValid() && thing == Owner.GameObject ) continue;
			var middle = thing.GetBounds().Center;
			var to = middle - ray.Position;
			if ( to.Length > Ballistics.Range ) continue;
			float dot = Vector3.Dot( to.Normal, ray.Forward );
			if ( dot < closest ) continue;
			var sight = Scene.Trace.Ray( ray.Position, middle ).IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "npc", "player" ).Run();
			if ( sight.Hit ) continue;
			(closest, best) = (dot, middle);
		}
		return best;
	}

	/// <summary>Rounds fired per trigger pull, and the wait after them.</summary>
	(int Count, float Pause) Burst => WeaponName is not null && WeaponCatalog.Bursts.TryGetValue( WeaponName, out var b ) ? b : (1, 0f);

	bool RapidFire => PrimaryAutomatic || Burst.Count > 1;

	int burstLeft;
	bool pulled;

	/// <summary>One pull (or holding, for an automatic one) fires the whole burst.</summary>
	bool WantsBurst()
	{
		if ( IsReloading || !HasPrimaryAmmo() ) burstLeft = 0;
		if ( burstLeft > 0 ) return true;
		// A pull during the wait counts once the wait is over.
		if ( base.WantsPrimaryAttack() ) pulled = true;
		else if ( PrimaryAutomatic || !Input.Down( "attack1" ) ) pulled = false;
		if ( !pulled || sinceShot < PrimaryDelay + Burst.Pause ) return false;
		pulled = false;
		burstLeft = Burst.Count;
		return true;
	}

	protected override bool WantsPrimaryAttack()
	{
		if ( Burst.Count > 1 ) return WantsBurst();
		if ( overheated ) return false;
		if ( Tuning.Mode is FireMode.Normal or FireMode.Scoped ) return base.WantsPrimaryAttack();
		if ( !releaseFire ) return false;
		releaseFire = false;
		return true;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		var own = new[] { Sounds.Shot, Sounds.First, Sounds.Last, Sounds.Dry, Sounds.Charge, Sounds.Hold };
		Audio.MarathonAudio.Preload( own.Concat( Audio.GunCues.Table( Sounds.Cues ).Values ) );
		if ( IsDisinjector ) Audio.MarathonAudio.Preload( [Disinjector.BeamStart, Disinjector.BeamLoop, Disinjector.BeamEnd, Disinjector.Launch, Disinjector.Bounce, Disinjector.Burst] );
		Anim.Ready();
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		// A round's velocity in the normal: see LaunchRounds.
		bool grenade = IsDisinjector && !shot.Hit && shot.Normal.Length > 2;
		if ( grenade || Flight is not null )
		{
			SpawnRound( grenade ? Disinjector.Grenade : Flight, shot, grenade );
			if ( !shot.NoEvents ) ShotEvents();
		}
		else if ( IsDisinjector )
		{
			beamEnd = shot.HitPosition;
			sinceBeam = 0;
			PostWeaponEvent( WeaponEvents.Attack );
		}
		else base.OnShootEffects( shot );
		// The rest is once a shot, not once a pellet.
		if ( shot.NoEvents ) return;
		Anim.Fire();
		if ( burstLeft > 0 ) burstLeft--;
		if ( grenade ) Audio.MarathonAudio.Post( Disinjector.Launch, Ear ); else PlayShot();
		if ( IsProxy || !Owner.IsValid() ) return;

		// The clips only kick the gun. How far the view is thrown is the gun's own table, scaled by its recoil figure.
		var kick = GunTuning.KickOf( WeaponName );
		float scale = Record.Recoil / 100f;
		var step = new Angles( Sandbox.Game.Random.Float( kick.PitchMax, kick.PitchMin ), -Sandbox.Game.Random.Float( kick.YawMin, kick.YawMax ), 0 ) * scale;
		thrown += step;
		Owner.EyeAngles += step;
	}

	void ShotEvents()
	{
		if ( !IsDisinjector ) WeaponModel?.OnAttack( null, null );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		Anim.Reload( Clip1 <= 0, ReloadTime );
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		Anim.ReloadEnded();
	}

	protected override void OnReloadCancelled()
	{
		base.OnReloadCancelled();
		Anim.ReloadEnded();
	}

	/// <summary>How far into the aim the view is, 0 to 1.</summary>
	float aim;
	bool grounded = true;
	/// <summary>Downward speed last frame, for the landing.</summary>
	float falling;
	/// <summary>The walk clip plays in full from this speed, the engine's own walking pace.</summary>
	const float WalkSpeed = 110f;

	/// <summary>The view zooms while aiming, and follows the camera movement in the clips (reloads nudge it).</summary>
	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		aim = aim.Approach( Anim.Aiming ? 1f : 0f, Time.Delta / MathF.Max( Record.AdsTime, 0.05f ) );
		view.Rotation *= Anim.CameraTurn;
		hipFov = view.FieldOfView;
		// A scoped gun is raised first, then the view switches to the scope's.
		float zoom = !HasScope ? MathX.Lerp( 1f, Record.Zoom, Ease( aim ) ) : Scoped ? Record.Zoom : 1f;
		view.FieldOfView = 2f * MathF.Atan( MathF.Tan( hipFov.DegreeToRadian() * 0.5f ) / zoom ).RadianToDegree();
	}

	/// <summary>
	/// The magnifying sights (2.5x and up) have a solid plate behind the lens: they are never
	/// looked through. Aiming with one replaces the gun with a scoped view.
	/// </summary>
	bool HasScope => Record.Zoom >= 2f;
	bool Scoped => HasScope && Anim.Aiming && aim >= 0.95f;

	float hipFov = 60f;
	static float Ease( float t ) => t * t * (3 - 2 * t);

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, in view );
		if ( !ViewModel.IsValid() ) return;

		Anim.SetAiming( (Input.Down( "attack2" ) || HoldAim) && !IsReloading && !IsDisinjector );
		if ( Owner.IsValid() )
		{
			Anim.SetSprinting( Input.Down( "run" ) && Owner.IsOnGround && Owner.Velocity.WithZ( 0 ).Length > 150f && !IsReloading );
			if ( grounded != Owner.IsOnGround )
			{
				grounded = Owner.IsOnGround;
				if ( grounded ) Anim.Landed( falling ); else if ( Owner.Velocity.z > 50f ) Anim.Jumped();
			}
			falling = grounded ? 0 : -Owner.Velocity.z;
			Anim.SetMovement( grounded ? Math.Clamp( Owner.Velocity.WithZ( 0 ).Length / WalkSpeed, 0, 1 ) : 0, Owner.IsDucking );
		}
		if ( !Anim.Step( Time.Delta ) ) return;

		// The arms and the gun move together, so the whole view model is shifted: onto the gun's
		// own line of sight as it's aimed, and further out as the view zooms, because the game
		// draws view models at their own field of view and zooming the world doesn't magnify them.
		float t = Ease( aim );
		var shift = Vector3.Zero;
		if ( t > 0 )
		{
			var aimed = Anim.AimedGun;
			var sight = aimed.PointToWorld( Game.GunSights.Line( Record, GearModel ) );
			float push = MathF.Tan( hipFov.DegreeToRadian() * 0.5f ) / MathF.Tan( view.FieldOfView.DegreeToRadian() * 0.5f );
			// A scope is never looked through, so its gun only follows its clip; lining it up as well
			// would bring the Outland's long stock up in front of the eye before the view switches.
			if ( !HasScope ) shift = new Vector3( sight.x * (push - 1f), -sight.y * t, -sight.z * t );
		}
		var root = new Transform( view.Position + view.Rotation * shift, view.Rotation );
		ViewModel.WorldTransform = root;

		if ( viewModelParts != ViewModel )
		{
			viewModelParts = ViewModel;
			gunRig = ViewModel.Components.Get<Game.GunRig>( FindMode.EverythingInSelfAndDescendants );
			gunObject = ViewModel.Children.FirstOrDefault( c => c.Name == "gun" );
			arms = ViewModel.Children.FirstOrDefault( c => c.Name == "arms" )?.Components.Get<SkinnedModelRenderer>();
		}
		if ( gunObject.IsValid() ) gunObject.LocalTransform = Anim.Gun;
		if ( gunRig.IsValid() ) gunRig.Hidden = Scoped;
		if ( arms.IsValid() ) arms.RenderOptions.Game = !Scoped;
		Anim.PoseGun( gunRig );
		Anim.PoseArms( arms, gunRig );
	}

	/// <summary>The sight mounted on this gun, or 0.</summary>
	uint Sight => Record.Attachments.FirstOrDefault( a => a.Socket == Socket.Scope ).Model;

	GameObject viewModelParts, gunObject;
	Game.GunRig gunRig;
	SkinnedModelRenderer arms;

	/// <summary>Keeps the weapon aimed down sights without the button held (for testing poses).</summary>
	[Property] public bool HoldAim { get; set; }

	/// <summary>Aiming down sights tightens the spread, to the published figure where there is one.</summary>
	public override Vector2 CurrentSpread => base.CurrentSpread * (anim?.Aiming == true ? AimedSpread : 1f);

	float AimedSpread => WeaponName is not null && WeaponCatalog.AimedSpread.TryGetValue( WeaponName, out var aimed )
		&& WeaponCatalog.Weapons.TryGetValue( WeaponName, out var stats ) ? aimed / stats.Spread : 0.35f;

	/// <summary>
	/// The game's hip-fire reticle, built from what the UI packages hold. Sizes are in 1/1080ths of
	/// screen height, as the game stores them.
	/// <list type="bullet">
	/// <item>Centre-dot module (widget 80A94045, every reticle): a 2/1080 dot (node 22, the 1x1
	/// white image) over a 3/1080 black backing at 25% opacity (node 21).</item>
	/// <item>Spread ticks (vector shape 80A94046, wired in by the reticle builder 80A94049): four
	/// copies at 0/90/180/270 degrees, each 3 wide and 13 long.</item>
	/// <item>State colours (808051CA): white, and grey (0.255) while the weapon can't fire.</item>
	/// </list>
	/// The railgun's screen (80A940A6) uses 7x1.3 dashes in place of the ticks. The sniper reticle's screen (80A9404E) uses the centre-dot module alone. The ticks sit on the
	/// projected spread cone, so they show the weapon's actual spread.
	/// </summary>
	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		using var scope = painter.Scope();
		if ( anim?.Aiming == true )
		{
			// The sight's own reticle, once the gun is nearly up.
			if ( aim < 0.95f || Game.SightReticle.Get( Sight ) is not { } reticle ) return;
			float view = Scene.Camera?.FieldOfView ?? 60f;
			float spread = MathF.Tan( MathF.Max( CurrentSpread.x, CurrentSpread.y ).DegreeToRadian() ) / MathF.Tan( view.DegreeToRadian() * 0.5f ) * Screen.Height * 0.5f;
			painter.BlendMode = BlendMode.Normal;
			reticle.Draw( painter, center, MathF.Tan( hipFov.DegreeToRadian() * 0.5f ), spread, OnTarget() );
			return;
		}

		float unit = Screen.Height / 1080f;
		bool blocked = !HasPrimaryAmmo() || IsReloading;
		var color = blocked ? new Color( 0.255f, 0.255f, 0.255f ) : Color.White;
		painter.BlendMode = BlendMode.Normal;

		if ( Record.Zoom < 2f )
		{
			float fov = Scene.Camera?.FieldOfView ?? 90f;
			float half = MathF.Max( CurrentSpread.x, CurrentSpread.y ).DegreeToRadian();
			float radius = MathF.Tan( half ) / MathF.Tan( fov.DegreeToRadian() * 0.5f ) * Screen.Height * 0.5f;
			radius = MathF.Max( radius, 4f * unit );
			// Railgun screen (80A940A6) swaps the ticks for modules 80A9408B / 80A940A4: one
			// 7 x 1.3 (1/1080ths) dash at each end of a horizontal and a vertical strip.
			bool railgun = WeaponName is "V00 Zeus RG" or "Ares RG";
			float width = (railgun ? 1.3f : 3f) * unit, length = (railgun ? 7f : 13f) * unit;
			for ( int i = 0; i < 4; i++ )
			{
				var dir = i switch { 0 => new Vector2( 0, -1 ), 1 => new Vector2( 1, 0 ), 2 => new Vector2( 0, 1 ), _ => new Vector2( -1, 0 ) };
				var side = new Vector2( -dir.y, dir.x );
				painter.Fill = Color.Black.WithAlpha( 0.25f );
				Bar( painter, center + dir * (radius - unit * 0.5f), dir, side, length + unit, width + unit );
				painter.Fill = color;
				Bar( painter, center + dir * radius, dir, side, length, width );
			}
		}

		painter.Fill = Color.Black.WithAlpha( 0.25f );
		Square( painter, center, 3f * unit );
		painter.Fill = color;
		Square( painter, center, 2f * unit );
	}

	/// <summary>Whether something that can be hurt is under the sight.</summary>
	bool OnTarget()
	{
		if ( !Owner.IsValid() || Scene.Camera is not { } camera ) return false;
		var hit = Scene.Trace.Ray( camera.WorldPosition, camera.WorldPosition + camera.WorldRotation.Forward * 10000f ).IgnoreGameObjectHierarchy( Owner.GameObject ).Run();
		return hit.Hit && hit.GameObject.IsValid() && hit.GameObject.Tags.HasAny( "player", "npc" );
	}

	static void Bar( Painter painter, Vector2 start, Vector2 dir, Vector2 side, float length, float width )
	{
		var w = side * (width * 0.5f);
		var end = start + dir * length;
		painter.Quad( start - w, start + w, end + w, end - w );
	}

	static void Square( Painter painter, Vector2 c, float size )
	{
		float h = size * 0.5f;
		painter.Quad( c + new Vector2( -h, -h ), c + new Vector2( h, -h ), c + new Vector2( h, h ), c + new Vector2( -h, h ) );
	}
}
