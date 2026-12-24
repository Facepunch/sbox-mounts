using Sandbox.Npcs;

namespace BlackOps2;

/// <summary>A gun that shoots as hard, as fast and as straight as the game says.</summary>
[Title( "Black Ops II Gun" ), Category( "Black Ops II" ), Icon( "sports_martial_arts" )]
public sealed partial class Gun : BaseCombatWeapon
{
	/// <summary>Marks damage from a hit in the head.</summary>
	internal const string HeadshotTag = "bo2_headshot";
	const float BulletForce = 300;
	/// <summary>How far the game's kick, a speed that a spring stops, turns the view for good and for a moment.</summary>
	const float KickAim = 0.006f, KickPunch = 0.02f;
	const float FirstBurst = 2, LastBurst = 5;

	/// <summary>The game's name for this gun.</summary>
	[Property] public string GunName { get; set; }
	/// <summary>The gun as it lies around while nobody has it.</summary>
	[Property] public SkinnedModelRenderer Loose { get; set; }

	/// <summary>The owner decides, but everyone has to know, as it makes shots more precise.</summary>
	[Sync] public bool IsAiming { get; private set; }

	int _burst;
	TimeUntil _nextClick;
	TimeSince _sinceNoise;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal GunKind Kind => Mount?.GetGun( GunName );
	static SoundLibrary Sounds => Mount?.Sounds;

	bool IsLocal => Owner.IsValid() && !IsProxy;
	bool IsFirstPerson => IsLocal && !Owner.ThirdPerson;

	/// <summary>Set up a new prefab.</summary>
	internal void Configure( GunKind kind )
	{
		var gun = kind.Weapon;
		GunName = gun.Name;
		DisplayName = kind.Title;
		UsesAmmo = UsesClips = AutoReload = !kind.Overheats;
		ClipMaxSize = gun.ClipSize;
		StartingAmmo = gun.StartAmmo;
		PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		PrimaryDelay = ShotDelay( kind );
		PrimaryAutomatic = gun.FireType is 0 or 7 || kind.Overheats;
		DeployTime = gun.RaiseTime;
		ReloadTime = gun.ReloadTime;
		IncrementalReloading = CanCancelReload = gun.Segmented;
		ReloadStartTime = gun.Segmented ? gun.ReloadStartTime : 0;
		Ballistics = new BallisticConfig
		{
			Damage = gun.Damage, Pellets = Math.Max( 1, gun.ShotCount ), Range = 10000, Force = BulletForce,
			// The game measures from the middle of the cone, s&box from side to side
			SpreadBase = gun.HipSpreadMin * 2, SpreadGrowth = Math.Max( 0, gun.HipSpreadMax - gun.HipSpreadMin ) * 2, SpreadRecovery = 0.4f
		};
		(HoldType, PreferredSlot) = gun.Class switch
		{
			_ when gun.Name.StartsWith( "usrpg" ) => ("shoulder", 4),
			4 or 13 => ("pistol_two_handed", 1),
			2 => ("smg", 2),
			3 => ("shotgun", 3),
			6 => ("rifle", 4),
			_ => ("rifle", gun.BoltAction ? 3 : 2)
		};
	}

	/// <summary>How long a reload takes, compared to normal.</summary>
	internal float ReloadScale { get; private set; } = 1;
	bool Owns( Perk perk ) => ZombiesMode.Has( Owner, perk );

	static float ShotDelay( GunKind kind ) => kind.Weapon.FireTime + (kind.Weapon.BoltAction ? kind.Weapon.RechamberTime : 0);

	protected override async Task OnLoad()
	{
		await base.OnLoad();
		// Players who join have to mount the game themselves
		await Sandbox.Mounting.Directory.Mount( GameMount.Id );
		if ( !this.IsValid() || Kind is not { } kind ) return;
		PrimaryAmmoType ??= GameResource.Load<BaseAmmoResource>( kind.AmmoPath );
		DisplayIcon ??= kind.Weapon.Icon is null ? null : Texture.Load( kind.IconPath );
		_ = Show( Loose, kind );
	}

	/// <summary>Give a renderer the gun's outside, without holding up the game.</summary>
	static async Task Show( SkinnedModelRenderer renderer, GunKind kind )
	{
		var model = await kind.LoadWorldAsync();
		if ( !renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		renderer.Model = model;
		renderer.Enabled = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Loose.IsValid() ) Loose.GameObject.Enabled = !IsHeld;
		TendKnife();
		TendSpecial();
		TendPerks();
		// An empty magazine takes longer, as the first round has to be chambered
		if ( IsReloading || Kind is not { } kind ) return;
		ReloadScale = Owns( Perk.SpeedCola ) ? Perks.SpeedColaReload : 1;
		ReloadTime = ReloadScale * (!IncrementalReloading && Clip1 <= 0 && kind.Weapon.ReloadEmptyTime > 0 ? kind.Weapon.ReloadEmptyTime : kind.Weapon.ReloadTime);
		if ( IncrementalReloading ) ReloadStartTime = ReloadScale * kind.Weapon.ReloadStartTime;
	}

	protected override void OnControl()
	{
		base.OnControl();
		Lift();
		IsAiming = Kind is { Weapon.CanAim: true } && Input.Down( "attack2" ) && !IsReloading && !IsDiving && !IsBusy;
	}

	protected override void OnHolstered()
	{
		PutKnifeAway();
		IsAiming = false;
		_burst = 0;
		_aim = 0;
		StopSpecial();
		base.OnHolstered();
	}

	/// <summary>How the holder moves, if that's the game's way.</summary>
	internal SoldierMove Move => Owner.IsValid() ? Owner.Mode as SoldierMove : null;
	internal bool IsDiving => Move is { IsDiving: true };

	internal void StopReload()
	{
		if ( IsReloading ) CancelReload();
	}

	public override bool CanPrimaryAttack() => !IsDiving && !IsBusy && !_overheated && base.CanPrimaryAttack();
	public override bool CanReload() => !IsDiving && !IsBusy && HasClip && base.CanReload();
	public override bool CanSecondaryAttack() => false;

	protected override bool WantsPrimaryAttack() => Kind is { Charges: true } ? ReadCharge() : _burst > 0 || base.WantsPrimaryAttack();

	public override Vector2 CurrentSpread => IsAiming && Kind is { } kind ? kind.Weapon.AimSpread * 2 * SpreadScale : base.CurrentSpread * (Owns( Perk.Deadshot ) ? Perks.DeadshotSpread : 1);

	public override void PrimaryAttack()
	{
		if ( Kind is { Special: not Special.None } special )
		{
			FireSpecial( special );
			return;
		}
		if ( Kind is not { } kind || !ZombiesMode.HasFreeAmmo( Owner ) && !TakePrimaryAmmo( 1 ) )
		{
			_burst = 0;
			return;
		}
		PrimaryDelay = ShotDelay( kind ) * (Owns( Perk.DoubleTap ) ? Perks.DoubleTapDelay : 1);
		TendBurst( kind );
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
			var volley = new ShotEffect[Ballistics.Pellets * (Owns( Perk.DoubleTap ) ? Perks.DoubleTapBullets : 1)];
			for ( int i = 0; i < volley.Length; i++ ) volley[i] = ShootPellet( kind, new Ray( aim.Position, Scatter( aim.Forward, spread ) ), i > 0 );
			ShootEffects( volley );
		}
		TimeSinceShoot = 0;
		Kick( kind );
	}

	void TendBurst( GunKind kind )
	{
		if ( kind.Weapon.FireType is < (int)FirstBurst or > (int)LastBurst ) return;
		_burst = (_burst > 0 ? _burst : kind.Weapon.FireType) - 1;
		if ( Clip1 <= 0 ) _burst = 0;
		if ( _burst == 0 ) PrimaryDelay += kind.Weapon.BurstDelay;
	}

	bool _reloaded, _aimed;
	TimeSince _sinceAim;
	Zombie _marked;

	/// <summary>What perks do with a gun, for the one who has it.</summary>
	void TendPerks()
	{
		if ( !IsLocal || !IsHeld ) return;
		bool reloads = IsReloading;
		if ( reloads && !_reloaded && Owns( Perk.Cherry ) && ClipMaxSize > 0 ) ZombiesMode.Spark( Owner, Clip1 / (float)ClipMaxSize );
		_reloaded = reloads;

		if ( IsAiming && !_aimed )
		{
			_sinceAim = 0;
			_marked = Owns( Perk.Deadshot ) ? FindHead() : null;
		}
		_aimed = IsAiming;
		if ( !_aimed || !_marked.IsValid() || _marked.IsDying || _sinceAim > Perks.DeadshotTime ) return;
		var way = Rotation.LookAt( _marked.HeadPosition - Owner.EyeTransform.Position ).Angles();
		float part = MathF.Min( 1, Time.Delta / MathF.Max( Perks.DeadshotTime - _sinceAim, Time.Delta ) );
		var eyes = Owner.EyeAngles;
		Owner.EyeAngles = new Angles( eyes.pitch + MathX.DeltaDegrees( eyes.pitch, way.pitch ) * part, eyes.yaw + MathX.DeltaDegrees( eyes.yaw, way.yaw ) * part, eyes.roll );
	}

	/// <summary>The zombie whose head is nearest to where the holder looks, if they can see it.</summary>
	Zombie FindHead()
	{
		var eye = Owner.EyeTransform;
		float Off( Zombie zombie ) => Vector3.GetAngle( eye.Forward, zombie.HeadPosition - eye.Position );
		return Scene.GetAllComponents<Zombie>().Where( x => !x.IsDying && x.WorldPosition.Distance( eye.Position ) < Perks.DeadshotRange && Off( x ) < Perks.DeadshotAngle ).OrderBy( Off )
			.FirstOrDefault( x => !Scene.Trace.Ray( eye.Position, x.HeadPosition ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip" ).Run().Hit );
	}

	static Vector3 Scatter( Vector3 direction, Vector2 spread )
	{
		float angle = Game.Random.Float( MathF.Tau ), off = MathF.Sqrt( Game.Random.Float() ) / 2;
		return (Rotation.LookAt( direction ) * new Angles( MathF.Sin( angle ) * off * spread.y, MathF.Cos( angle ) * off * spread.x, 0 ).ToRotation()).Forward;
	}

	ShotEffect ShootPellet( GunKind kind, Ray ray, bool silent )
	{
		var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
		var gun = kind.Weapon;
		var location = GunHit.LocationOf( hit.Hitbox );
		float damage = gun.FarDamage > 0 && gun.MaxRange > gun.FullDamageRange
			? MathX.Lerp( gun.Damage, gun.FarDamage, MathX.LerpInverse( hit.Distance, gun.FullDamageRange, gun.MaxRange ) ) : gun.Damage;
		damage *= GunHit.ScaleAt( gun, location );

		var tags = new TagSet { "bullet" };
		GunHit.Mark( tags, location, hit.Hitbox );
		// The gun's own numbers count for the head, not Sandbox's
		if ( hit.Hit ) ShootBullet( hit, damage, GunHit.PushOn( hit.GameObject, kind, Ballistics.Force ), tags, false );
		return new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, null, silent );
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
		var turn = new Angles( -Between( kick.PitchMin, kick.PitchMax ), Between( kick.YawMin, kick.YawMax ), 0 ) * (Owns( Perk.Deadshot ) ? Perks.DeadshotKick : 1);
		Owner.EyeAngles += turn * KickAim;
		if ( !Owner.ThirdPerson ) Scene.Camera?.AddPunch( turn * KickPunch, 1, 0.25f );
	}

	static float Between( float a, float b ) => Game.Random.Float( MathF.Min( a, b ), MathF.Max( a, b ) );

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		ShowStreak( shot );
		if ( shot.NoEvents || Kind is not { } kind ) return;
		if ( Owner.IsValid() ) Owner.GetComponent<SoldierBody>()?.Shoot();
		if ( IsLocal ) Sounds?.PlayFlat( kind.Weapon.FireSoundPlayer ?? kind.Weapon.FireSound );
		else Sounds?.PlayLayered( kind.Weapon.FireSound ?? kind.Weapon.FireSoundPlayer, GameObject );

		if ( !Networking.IsHost || !Owner.IsValid() || _sinceNoise < 0.25f ) return;
		_sinceNoise = 0;
		Scene.GetSystem<NpcSystem>()?.EmitStimulus( StimulusKinds.Gunshot, Owner.WorldPosition, Owner.GameObject, radius: 3000f, lifetime: 1.5f );
	}

	int _bullets;

	void ShowStreak( ShotEffect shot )
	{
		if ( Kind?.Tracer is not { } look || _bullets++ % Math.Max( 1, look.Every ) != 0 ) return;
		var model = IsFirstPerson ? ViewModel : WorldModel;
		var muzzle = model.IsValid() ? model.GetComponentInChildren<BaseWeaponModel>()?.MuzzleGameObject : null;
		if ( muzzle.IsValid() ) EffectSystem.Shoot( Scene, look, muzzle.WorldPosition, shot.HitPosition );
	}

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit && GunHit.IsFlesh( shot.HitObject, shot.Surface ) && Sounds is { } sounds )
		{
			ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal );
			GunHit.Bleed( sounds, shot.HitObject, shot.HitPosition, GetShotDirection( shot ), Kind?.Weapon.Class is 0 or 1 or 3, !shot.NoEvents );
		}
		else base.OnShootImpact( shot );
	}

	/// <summary>Like in the game, an empty gun reloads by itself once the last shot is over.</summary>
	protected override bool WantsReload() => HasClip && (base.WantsReload() || Clip1 == 0 && _burst == 0 && Move is not { IsSprinting: true } && TimeSinceShoot > PrimaryDelay && CanReload());

	public override void DryFire()
	{
		if ( !_nextClick || Kind is not { } kind ) return;
		_nextClick = 0.4f;
		Sounds?.PlayFlat( kind.Weapon.EmptySound );
	}

	protected override bool OnDrop()
	{
		var player = Owner;
		if ( !player.IsValid() ) return base.OnDrop();

		var eye = player.EyeTransform;
		var velocity = player.Velocity + eye.Forward * 200 + Vector3.Up * 100;
		Network.DropOwnership();
		GameObject.SetParent( null, true );
		GameObject.Enabled = true;
		WorldPosition = eye.Position + eye.Forward * 48;
		Slot = -1;
		if ( GetComponent<Rigidbody>( true ) is { } body )
		{
			body.Velocity = velocity;
			body.AngularVelocity = Vector3.Random * 8;
		}
		return true;
	}

	protected override void OnDestroy()
	{
		StopSpecial();
		DestroyViewModel();
		DestroyWorldModel();
		base.OnDestroy();
	}
}
