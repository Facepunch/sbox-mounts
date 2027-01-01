using Sandbox.Npcs;

namespace IWEngine.ModernWarfare2;

/// <summary>A gun that shoots as hard, as fast and as straight as the game says.</summary>
[Title( "Modern Warfare 2 Gun" ), Category( "Modern Warfare 2" ), Icon( "sports_martial_arts" )]
public sealed partial class Gun : Held
{
	const float BulletForce = 300;
	/// <summary>How far the game's kick, a speed that a spring stops, turns the view for good and for a moment.</summary>
	const float KickAim = 0.006f, KickPunch = 0.02f;

	/// <summary>The owner decides, but everyone has to know, as it makes shots more precise.</summary>
	[Sync] public bool IsAiming { get; private set; }
	internal override bool IsAimed => IsAiming;
	internal override bool HasClip => true;

	TimeUntil _nextClick;
	TimeSince _sinceNoise;

	internal override void Configure( GunKind kind )
	{
		var gun = kind.Weapon;
		GunName = gun.Name;
		DisplayName = kind.Title;
		UsesAmmo = UsesClips = AutoReload = true;
		StartingAmmo = kind.StartAmmo;
		Use( kind );
	}

	/// <summary>Shoot like this from now on, which can be what's under the barrel.</summary>
	void Use( GunKind kind )
	{
		var gun = kind.Weapon;
		ClipMaxSize = gun.ClipSize;
		PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		PrimaryDelay = Delay( kind );
		PrimaryAutomatic = kind.Burst == 0;
		UsePair( kind );
		DeployTime = gun.RaiseTime;
		ReloadTime = kind.ReloadTime;
		IncrementalReloading = CanCancelReload = gun.Segmented;
		ReloadStartTime = gun.Segmented ? gun.ReloadStartTime : 0;
		Ballistics = new BallisticConfig
		{
			Damage = gun.Damage,
			Pellets = Math.Max( 1, gun.ShotCount ),
			Range = 10000,
			Force = BulletForce,
			// The game measures from the middle of the cone, s&box from side to side
			SpreadBase = gun.HipSpreadMin * 2,
			SpreadGrowth = Math.Max( 0, gun.HipSpreadMax - gun.HipSpreadMin ) * 2,
			SpreadRecovery = 0.4f
		};
		(HoldType, PreferredSlot) = gun.Class switch
		{
			5 => ("pistol_two_handed", 1),
			3 => ("smg", 2),
			4 => ("shotgun", 3),
			7 => ("shoulder", 4),
			_ => ("rifle", gun.BoltAction ? 3 : 2)
		};
	}

	/// <summary>Those with quick fingers and hands shoot and reload faster.</summary>
	float Delay( GunKind kind ) => ShotDelay( kind );
	float ReloadShare => Match.Has( Owner, Perks.SleightOfHand ) ? Perks.ReloadLess : 1;
	internal override float HasteOf( GunAction action ) => action switch
	{
		GunAction.Reload or GunAction.ReloadEmpty or GunAction.ReloadStart or GunAction.ReloadEnd => 1 / ReloadShare,
		_ => 1
	};

	static float ShotDelay( GunKind kind ) => kind.Weapon.FireTime + (kind.Weapon.BoltAction ? kind.Weapon.RechamberTime : 0);

	protected override void OnUpdate()
	{
		base.OnUpdate();
		TendParts();
		TendOther();
		SwayScope();
		// An empty magazine takes longer, as the first round has to be chambered
		if ( IsReloading || Kind is not { } kind ) return;
		ReloadTime = (!IncrementalReloading && Clip1 <= 0 && kind.Weapon.ReloadEmptyTime > 0 ? kind.Weapon.ReloadEmptyTime : kind.ReloadTime) * ReloadShare;
		ReloadStartTime = (kind.Weapon.Segmented ? kind.Weapon.ReloadStartTime : 0) * ReloadShare;
		PrimaryDelay = Delay( kind );
	}

	protected override void OnControl()
	{
		if ( Kind is { IsShield: true } )
		{
			ReadKnifeKey();
			if ( Input.Pressed( "attack1" ) ) Swing();
			return;
		}
		base.OnControl();
		IsAiming = Kind is { Weapon.CanAim: true, IsPair: false } && Input.Down( "attack2" ) && !IsReloading && !IsKnifing && !HandsFull;
		ReadOtherKey();
		// The rest of a burst comes by itself
		if ( _shotsLeft > 0 && _nextShot && Kind is { } kind ) Shoot( kind );
	}

	protected override void OnHolstered()
	{
		IsAiming = false;
		_aim = 0;
		_shotsLeft = 0;
		base.OnHolstered();
	}

	public override bool CanPrimaryAttack() => !Match.IsFrozen && !IsKnifing && !HandsFull && _shotsLeft == 0 && MayLaunch && base.CanPrimaryAttack();
	public override bool CanReload() => !HandsFull && !IsKnifing && _shotsLeft == 0 && (base.CanReload() || CanReloadLeft);

	public override Vector2 CurrentSpread => IsAiming && Kind is { } kind ? kind.Weapon.AimSpread * 2 * SpreadScale : base.CurrentSpread * StanceSpread * (Match.Has( Owner, Perks.SteadyAim ) ? Perks.SpreadLess : 1);

	/// <summary>Those who are low shoot straighter.</summary>
	float StanceSpread
	{
		get
		{
			if ( Kind?.Weapon is not { HipSpreadMin: > 0 } gun || Owner is not { IsDucking: true } ) return 1;
			var (least, most) = (gun.CrouchSpreadMin, gun.CrouchSpreadMax);
			// It goes from the narrow one to the wide one with every shot
			float grown = gun.HipSpreadMax > gun.HipSpreadMin ? Math.Clamp( (base.CurrentSpread.x / MathF.Max( SpreadScale, 0.01f ) / 2 - gun.HipSpreadMin) / (gun.HipSpreadMax - gun.HipSpreadMin), 0, 1 ) : 0;
			return MathX.Lerp( least, most, grown ) / MathX.Lerp( gun.HipSpreadMin, gun.HipSpreadMax, grown );
		}
	}

	public override void PrimaryAttack()
	{
		if ( Kind is not { } kind ) return;
		_shotsLeft = Math.Max( 1, kind.Burst );
		_side = false;
		Shoot( kind );
	}

	/// <summary>Shots of a burst that are still to come.</summary>
	int _shotsLeft;
	TimeUntil _nextShot;
	/// <summary>How long it takes until the next burst.</summary>
	const float BurstPause = 0.2f;

	void Shoot( GunKind kind )
	{
		if ( IsKnifing || IsReloading || !(_side ? TakeSecondaryAmmo( 1 ) : TakePrimaryAmmo( 1 )) )
		{
			_shotsLeft = 0;
			return;
		}
		_shotsLeft--;
		_nextShot = Delay( kind );
		if ( _side ) SetNextSecondaryFire( Delay( kind ) + (kind.Burst > 1 ? BurstPause : 0) );
		else SetNextPrimaryFire( Delay( kind ) + (kind.Burst > 1 ? BurstPause : 0) );
		if ( kind.IsPair ) Point( _side );

		var aim = AimRay;
		var spread = CurrentSpread;
		if ( kind.Launches )
		{
			ShootEffects();
			Launch( aim.Position, Scatter( aim.Forward, spread ), _locked ? _wanted : null, _locked ? _spot : default );
			ForgetLock();
		}
		else
		{
			bool full = (_side ? Clip2 : Clip1) + 1 >= kind.Weapon.ClipSize;
			var volley = new List<ShotEffect>();
			for ( int i = 0; i < Ballistics.Pellets; i++ ) ShootPellet( kind, new Ray( aim.Position, Scatter( aim.Forward, spread ) ), i > 0, volley );
			ShootEffects( volley.ToArray() );
			CountHits( kind, full, volley );
		}
		TimeSinceShoot = 0;
		Kick( kind );
	}

	/// <summary>Every shot since the magazine was full has hit an enemy.</summary>
	bool _allHit;

	void CountHits( GunKind kind, bool full, List<ShotEffect> volley )
	{
		if ( !IsLocal || kind.IsPair || Match.Current is not { } match || !Match.IsRunning ) return;
		_allHit = (full || _allHit) && volley.Any( x => match.IsFoe( x.HitObject ) );
		var deed = kind.Weapon.Class switch { 0 => "ch_surgical_assault", 1 => "ch_surgical_sniper", 2 => "ch_surgical_lmg", 3 => "ch_surgical_smg", _ => null };
		if ( _allHit && Clip1 == 0 && deed is not null ) match.Achieve( [deed], 1 );
	}

	static Vector3 Scatter( Vector3 direction, Vector2 spread )
	{
		float angle = Game.Random.Float( MathF.Tau ), off = MathF.Sqrt( Game.Random.Float() ) / 2;
		return (Rotation.LookAt( direction ) * new Angles( MathF.Sin( angle ) * off * spread.y, MathF.Cos( angle ) * off * spread.x, 0 ).ToRotation()).Forward;
	}

	/// <summary>One bullet, with everything that it goes through.</summary>
	void ShootPellet( GunKind kind, Ray ray, bool silent, List<ShotEffect> shown )
	{
		bool pierced = false;
		foreach ( var (hit, power, far) in Piercing.Follow( Mount, kind, false, ray, Ballistics.Range, ( a, b ) => BulletTrace( new Ray( a, (b - a).Normal ), a.Distance( b ), Ballistics.Radius ) ) )
		{
			shown.Add( Strike( kind, hit, power, far, silent, pierced ) );
			silent = true;
			pierced |= hit.Hit && !GunHit.IsFlesh( hit.GameObject, hit.Surface );
		}
	}

	ShotEffect Strike( GunKind kind, SceneTraceResult hit, float power, float far, bool silent, bool pierced )
	{
		var gun = kind.Weapon;
		var location = GunHit.LocationOf( hit.Hitbox );
		float damage = gun.FarDamage > 0 && gun.MaxRange > gun.FullDamageRange
			? MathX.Lerp( gun.Damage, gun.FarDamage, MathX.LerpInverse( far, gun.FullDamageRange, gun.MaxRange ) ) : gun.Damage;
		damage *= GunHit.ScaleAt( gun, location ) * power;

		var tags = new TagSet { "bullet" };
		// The gun's own numbers count for the head, not Sandbox's
		bool head = GunHit.IsHead( location );
		_headshot |= head;
		if ( head ) tags.Add( GunHit.HeadTag );
		if ( pierced ) tags.Add( Match.PierceTag );
		if ( hit.Hit ) ShootBullet( hit, damage, GunHit.PushOn( hit.GameObject, kind, Ballistics.Force ), tags, false );
		return new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, null, silent );
	}

	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius ) => Scene.Trace.Ray( ray, distance )
		.IgnoreGameObjectHierarchy( Holder?.GameObject ?? GameObject ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip" ).Radius( radius ).UseHitboxes();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Launch( Vector3 from, Vector3 direction, GameObject target, Vector3 spot )
	{
		if ( Kind is not { } kind || direction.IsNearlyZero() ) return;
		GunProjectile.Launch( kind, Attacker, GameObject, from, direction.Normal, target, spot );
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
		if ( WorldModel.IsValid() && WorldModel.GetComponent<GunBody>() is { } outside ) outside.ShootsLeft = _shownSide;
		base.OnShootEffects( shot );
		ShowStreak( shot );
		if ( shot.NoEvents || Kind is not { } kind ) return;
		if ( Owner.IsValid() )
		{
			Replay.Shoots( Owner.GameObject );
			if ( !kind.Weapon.Silenced ) Match.Ping( Owner.GameObject );
			Owner.GetComponent<SoldierBody>()?.Shoot();
		}
		if ( IsLocal )
		{
			Sounds?.PlayFlat( kind.Weapon.FireSoundPlayer ?? kind.Weapon.FireSound );
			Replay.Hears( Mount, kind.Weapon.FireSound ?? kind.Weapon.FireSoundPlayer, Owner.WorldPosition + Vector3.Up * 50 );
		}
		else Sounds?.Play( kind.Weapon.FireSound ?? kind.Weapon.FireSoundPlayer, GameObject, Vector3.Zero );

		if ( !Networking.IsHost || !Owner.IsValid() || _sinceNoise < 0.25f ) return;
		_sinceNoise = 0;
		if ( !kind.Weapon.Silenced ) EnemySoldier.Hear( Scene, Owner.GameObject, Owner.WorldPosition );
		Scene.GetSystem<NpcSystem>()?.EmitStimulus( StimulusKinds.Gunshot, Owner.WorldPosition, Owner.GameObject, radius: 3000f, lifetime: 1.5f );
	}

	int _bullets;
	/// <summary>Whether the last bullet of this player was a hit in the head.</summary>
	bool _headshot;

	void ShowStreak( ShotEffect shot )
	{
		if ( Kind?.Tracer is not { } look || _bullets++ % Math.Max( 1, look.Every ) != 0 ) return;
		var model = IsFirstPerson ? ViewModel : WorldModel;
		var muzzle = model.IsValid() ? model.GetComponentInChildren<BaseWeaponModel>() switch { GunView view => view.MuzzleOf( _shownSide ), GunBody body => body.Muzzle, _ => null } : null;
		if ( muzzle.IsValid() ) Effects.Shoot( Scene, look, muzzle.WorldPosition, shot.HitPosition );
		if ( muzzle.IsValid() && !IsLocal ) GunHit.Whizz( Scene, muzzle.WorldPosition, shot.HitPosition );
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit && GunHit.IsFlesh( shot.HitObject, shot.Surface ) && Sounds is { } sounds )
		{
			GunHit.Bleed( sounds, shot.HitObject, shot.HitPosition, GetShotDirection( shot ), Kind?.HitRow != Ground.Small, !shot.NoEvents, _headshot );
			_headshot = false;
		}
		else if ( shot.Hit && Kind is { } kind && Mount is { Sounds: not null } mount && GunHit.Strike( Scene, mount, kind.HitRow, shot.Surface, shot.HitPosition, shot.Normal, !shot.NoEvents ) ) return;
		else base.OnShootImpact( shot );
	}

	/// <summary>Like in the game, an empty gun reloads by itself once the last shot is over.</summary>
	protected override bool WantsReload() => base.WantsReload() || Clip1 == 0 && (Kind?.IsPair != true || Clip2 == 0) && TimeSinceShoot > PrimaryDelay && CanReload();

	public override void DryFire()
	{
		if ( !_nextClick || Kind is not { } kind ) return;
		_nextClick = 0.4f;
		Sounds?.PlayFlat( kind.Weapon.EmptySound );
	}
}
