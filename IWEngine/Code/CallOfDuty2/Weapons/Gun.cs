using Sandbox.Npcs;

namespace IWEngine.CallOfDuty2;

/// <summary>A gun that shoots as hard, as fast and as straight as the game says.</summary>
[Title( "Call of Duty 2 Gun" ), Category( "Call of Duty 2" ), Icon( "sports_martial_arts" )]
public sealed partial class Gun : Held
{
	const float BulletForce = 300;
	/// <summary>How far the game's kick, a speed that a spring stops, turns the view for good and for a moment.</summary>
	const float KickAim = 0.006f, KickPunch = 0.02f;

	/// <summary>The owner decides, but everyone has to know, as it makes shots more precise.</summary>
	[Sync] public bool IsAiming { get; private set; }
	internal override bool IsAimed => IsAiming;
	/// <summary>It fires the other way that it can.</summary>
	[Sync] public bool IsSwitched { get; private set; }
	internal override GunKind Kind => base.Kind is { } kind ? IsSwitched && kind.Other is { } other ? other : kind : null;

	TimeUntil _nextClick;
	TimeSince _sinceNoise;

	/// <summary>Sandbox has nothing on the game's own key for this.</summary>
	const string SwitchKey = "M";
	TimeUntil _switched;

	internal override void Configure( GunKind kind )
	{
		var gun = kind.Weapon;
		GunName = gun.Name;
		DisplayName = kind.Title;
		UsesAmmo = UsesClips = AutoReload = !gun.IsBinoculars;
		ClipMaxSize = gun.ClipSize;
		StartingAmmo = gun.StartAmmo > 0 ? gun.StartAmmo : gun.MaxAmmo;
		PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		DeployTime = gun.RaiseTime;
		ReloadTime = gun.ReloadTime;
		IncrementalReloading = CanCancelReload = gun.Segmented;
		// The first rounds go in before that is over
		ReloadStartTime = gun.Segmented ? MathF.Max( 0.01f, gun.Number( "reloadStartAddTime", gun.ReloadStartTime ) - gun.ReloadTime ) : 0;
		SetMode( kind );
		(HoldType, PreferredSlot) = gun.Class switch
		{
			"pistol" => ("pistol_two_handed", 1),
			"smg" => ("smg", 2),
			"spread" => ("shotgun", 3),
			"item" => ("holditem", 5),
			"rocketlauncher" => ("shoulder", 4),
			_ => ("rifle", gun.BoltAction ? 3 : 2)
		};
	}

	/// <summary>Those with a bolt need a moment to load the next round.</summary>
	static float ShotDelay( GunKind kind ) => kind.Weapon.FireTime + (kind.Weapon.BoltAction ? kind.Weapon.RechamberTime : 0);

	/// <summary>What's different when it fires another way.</summary>
	void SetMode( GunKind kind )
	{
		PrimaryDelay = ShotDelay( kind );
		PrimaryAutomatic = kind.IsAutomatic;
		Ballistics = new BallisticConfig
		{
			Damage = kind.Weapon.Damage,
			Pellets = kind.Weapon.Pellets,
			Range = 10000,
			Force = BulletForce,
			// The game measures from the middle of the cone, s&box from side to side
			SpreadBase = kind.Weapon.StandSpread * 2,
			SpreadGrowth = Math.Max( 0, kind.Weapon.MostSpread - kind.Weapon.StandSpread ) * 2,
			SpreadRecovery = 0.4f
		};
	}

	/// <summary>Between firing on its own and one shot at a time, for those that can do both.</summary>
	internal void Switch()
	{
		if ( base.Kind?.Other is null || IsReloading || IsStriking || !_switched ) return;
		var before = Kind;
		IsSwitched = !IsSwitched;
		SetMode( Kind );
		float time = MathF.Max( 0.2f, before.Weapon.Number( "altDropTime" ) + Kind.Weapon.Number( "altRaiseTime" ) );
		_switched = time;
		SetNextPrimaryFire( time );
		View?.Act( GunAction.Switch );
		Sounds?.PlayFlat( before.Weapon["altSwitchSound"] );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		TendHeat();
		// An empty magazine takes longer, as the first round has to be chambered
		if ( IsReloading || Kind is not { } kind ) return;
		ReloadTime = !IncrementalReloading && Clip1 <= 0 && kind.Weapon.ReloadEmptyTime > 0 ? kind.Weapon.ReloadEmptyTime : kind.Weapon.ReloadTime;
	}

	protected override void OnControl()
	{
		base.OnControl();
		if ( Input.Keyboard.Pressed( SwitchKey ) ) Switch();
		if ( Kind is { Weapon.IsBinoculars: true } )
		{
			// There's nothing else to do with them
			IsAiming = !Match.IsFrozen;
			return;
		}
		IsAiming = Kind is { Weapon.CanAim: true } gun && Input.Down( "attack2" ) && !IsReloading && !IsStriking && !HandsFull && !Match.IsFrozen
			// Those with a scope have to look away to load the next round
			&& (gun.Weapon.Is( "rechamberWhileAds" ) || !gun.Weapon.BoltAction || TimeSinceShoot < gun.Weapon.FireTime || TimeSinceShoot > PrimaryDelay);
	}

	protected override void OnHolstered()
	{
		IsAiming = false;
		_aim = 0;
		base.OnHolstered();
	}

	public override bool CanPrimaryAttack() => HasClip && !IsStriking && !HandsFull && !Match.IsFrozen && base.CanPrimaryAttack();
	internal override bool HasClip => Kind is { Weapon.IsBinoculars: false };
	public override bool CanReload() => !HandsFull && HasClip && !IsStriking && HasRoom && base.CanReload();
	/// <summary>Some only take a whole clip at once.</summary>
	bool HasRoom => Kind is not { Weapon: { NeedsRoom: true } gun } || (gun.Segmented ? ClipMaxSize - Clip1 >= gun.RoundsEach : Clip1 == 0);

	/// <summary>The engine puts in one round at a time. Whatever else is on the clip follows here.</summary>
	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		if ( !Networking.IsHost || Kind is not { Weapon.RoundsEach: > 1 and var each } ) return;
		int more = Math.Min( each - 1, Math.Min( ClipMaxSize - Clip1, Ammo1 ) );
		if ( more > 0 ) Clip1 += TakeReserveAmmo( PrimaryAmmoType, more );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( IsLocal || !Owner.IsValid() || Kind is not { Weapon: { } gun } ) return;
		Sounds?.Play( (gun.Segmented ? gun["reloadStartSound"] : null) ?? gun["reloadSound"], Owner.GameObject, Vector3.Up * 45 );
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( IncrementalReloading && Kind is { } kind ) SetNextPrimaryFire( kind.Weapon.ReloadEndTime );
	}
	public override bool CanSecondaryAttack() => false;

	public override Vector2 CurrentSpread => IsAiming && Kind is { } kind ? kind.Weapon.AimSpread * 2 * SpreadScale : base.CurrentSpread * StanceSpread;

	float _heat;

	/// <summary>Moving makes shots go wide, and standing still brings them back together.</summary>
	void TendHeat()
	{
		if ( IsProxy || !Owner.IsValid() || Kind is not { Weapon: { } gun } ) return;
		float speed = Owner.IsOnGround ? Owner.Velocity.WithZ( 0 ).Length / SoldierMove.Speed : 1;
		_heat = Math.Clamp( _heat + (speed * gun.SpreadMove - gun.SpreadDecay) * Time.Delta / MathF.Max( 0.1f, gun.MostSpread - gun.StandSpread ), 0, 1 );
	}

	/// <summary>Those who are low shoot straighter, those who move don't.</summary>
	float StanceSpread
	{
		get
		{
			if ( Kind?.Weapon is not { StandSpread: > 0 } gun ) return 1;
			float least = SoldierMove.Of( Owner )?.Stance switch { Stance.Crouched => gun.CrouchSpread, Stance.Prone => gun.ProneSpread, _ => gun.StandSpread };
			float now = MathF.Max( 0.01f, base.CurrentSpread.x / MathF.Max( SpreadScale, 0.01f ) / 2 ), grown = Math.Clamp( (now - gun.StandSpread) / MathF.Max( 0.1f, gun.MostSpread - gun.StandSpread ), 0, 1 );
			return MathX.Lerp( least, gun.MostSpread, MathF.Max( grown, _heat ) ) / now;
		}
	}

	public override void PrimaryAttack()
	{
		if ( Kind is not { } kind || !TakePrimaryAmmo( 1 ) ) return;
		PrimaryDelay = ShotDelay( kind );
		SetNextPrimaryFire( PrimaryDelay );

		var aim = AimRay;
		var spread = CurrentSpread;
		if ( kind.Launches )
		{
			ShootEffects();
			Launch( aim.Position, Scatter( aim.Forward, spread ) );
		}
		else
		{
			var shots = new ShotEffect[kind.Weapon.Pellets];
			for ( int i = 0; i < shots.Length; i++ ) shots[i] = Shoot( kind, new Ray( aim.Position, Scatter( aim.Forward, spread ) ) ) with { NoEvents = i > 0 };
			ShootEffects( shots );
		}
		TimeSinceShoot = 0;
		Kick( kind );
	}

	static Vector3 Scatter( Vector3 direction, Vector2 spread )
	{
		float angle = Game.Random.Float( MathF.Tau ), off = MathF.Sqrt( Game.Random.Float() ) / 2;
		return (Rotation.LookAt( direction ) * new Angles( MathF.Sin( angle ) * off * spread.y, MathF.Cos( angle ) * off * spread.x, 0 ).ToRotation()).Forward;
	}

	ShotEffect Shoot( GunKind kind, Ray ray )
	{
		var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
		var place = GunHit.PlaceOf( hit.Hitbox );
		var tags = new TagSet { "bullet" };
		if ( GunHit.IsHead( place ) ) tags.Add( GunHit.HeadTag );
		if ( hit.Hit ) ShootBullet( hit, kind.Weapon.DamageAt( hit.Distance ) * kind.Weapon.ScaleAt( place ), GunHit.PushOn( hit.GameObject, kind, Ballistics.Force ), tags, false );
		return new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, null, false );
	}

	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius ) => Scene.Trace.Ray( ray, distance )
		.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip" ).Radius( radius ).UseHitboxes();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 from, Vector3 direction )
	{
		if ( Kind is not { } kind || direction.IsNearlyZero() ) return;
		GunProjectile.Launch( kind, Attacker, GameObject, from, direction.Normal );
	}

	void Kick( GunKind kind )
	{
		if ( !IsLocal ) return;
		var kick = IsAiming ? kind.Weapon.AimKick : kind.Weapon.HipKick;
		var turn = new Angles( -Between( kick.PitchMin, kick.PitchMax ), Between( kick.YawMin, kick.YawMax ), 0 );
		Owner.EyeAngles += turn * KickAim;
		if ( !Owner.ThirdPerson ) Scene.Camera?.AddPunch( turn * KickPunch, 1, 0.25f );
	}

	static float Between( float a, float b ) => Game.Random.Float( MathF.Min( a, b ), MathF.Max( a, b ) );

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		ShowStreak( shot );
		if ( shot.NoEvents || Kind is not { } kind ) return;
		if ( Owner.IsValid() )
		{
			Replay.Shoots( Owner.GameObject );
			Owner.GetComponent<SoldierBody>()?.Shoot();
		}
		var key = Clip1 == 0 && kind.Weapon["lastShotSound"] is not null ? "lastShotSound" : "fireSound";
		var sound = kind.Weapon[key];
		if ( IsLocal )
		{
			Replay.Hears( Mount, sound, Owner.WorldPosition + Vector3.Up * 50 );
			Sounds?.PlayFlat( kind.Weapon.OwnSound( key ) );
		}
		else Sounds?.Play( sound, GameObject );

		if ( !Networking.IsHost || !Owner.IsValid() || _sinceNoise < 0.25f ) return;
		_sinceNoise = 0;
		Scene.GetSystem<NpcSystem>()?.EmitStimulus( StimulusKinds.Gunshot, Owner.WorldPosition, Owner.GameObject, radius: 3000f, lifetime: 1.5f );
	}

	int _bullets;

	void ShowStreak( ShotEffect shot )
	{
		if ( Kind is not { Launches: false } ) return;
		var model = IsFirstPerson ? ViewModel : WorldModel;
		var muzzle = model.IsValid() ? model.GetComponentInChildren<BaseWeaponModel>()?.MuzzleGameObject : null;
		var from = muzzle.IsValid() ? muzzle.WorldPosition : WorldPosition;
		if ( _bullets++ % GunHit.Tracer.Every == 0 ) Effects.Shoot( Scene, GunHit.Tracer, from, shot.HitPosition );
		if ( !IsLocal ) GunHit.Whizz( Scene, Owner, from, shot.HitPosition );
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit ) GunHit.Land( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ), Kind is { Weapon.IsRifle: true } );
	}

	/// <summary>Like in the game, an empty gun reloads by itself once the last shot is over.</summary>
	protected override bool WantsReload() => HasClip && (base.WantsReload() || Clip1 == 0 && TimeSinceShoot > PrimaryDelay && CanReload());

	public override void DryFire()
	{
		if ( !_nextClick || Kind is not { } kind ) return;
		_nextClick = 0.4f;
		Sounds?.PlayFlat( "player_out_of_ammo" );
	}
}
