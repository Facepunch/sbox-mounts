using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public abstract class EagleWeapon : PairedHandgun
{
	[Sync( SyncFlags.FromHost )] public bool LaserEnabled { get; private set; }
	TimeUntil _nextLaserToggle;
	TimeUntil _nextLaserHeadCheck;
	readonly System.Random _laserRandom = new();
	SpriteRenderer _laserDot;
	PointLight _laserLight;
	Vector2 _laserSpriteSize;

	internal override string PairedPickupPath => "mount://bhl/entities/items/weapon_eagledual.prefab";
	internal override string ShotSound => IsProxy || Owner is { ThirdPerson: true } ? "weapons/357_shot1_w.wav" : "weapons/desert_eagle_fire.wav";
	internal override int PlayerMuzzleFlash => 31;
	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.03490f : 0.04362f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		ClipMaxSize = 9;
		PrimaryDelay = 0.3f;
		PrimaryAutomatic = false;
		SecondaryDelay = 0.2f;
		ReloadTime = 0.7f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 34, Range = 8192, Radius = 0 };
	}

	protected override void OnHolstered()
	{
		HideLaser();
		base.OnHolstered();
	}

	public override bool HasSecondaryAmmo() => true;
	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}

		PlayDryFireAnimation();
		PlaySample( "weapons/357_cock1.wav", 0.8f, attenuation: 0.8f );
		SetNextPrimaryFire( DryFireDelay );
	}

	internal abstract float DryFireDelay { get; }
	internal virtual void PlayDryFireAnimation() { }

	public override void SecondaryAttack() => ToggleLaser();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ToggleLaser()
	{
		if ( !IsActive || !Owner.IsValid() || IsReloading || _nextLaserToggle > 0 ) return;
		LaserEnabled = !LaserEnabled;
		_nextLaserToggle = SecondaryDelay;
		ContentMount?.NpcAudio.Emit( "common/wpn_moveselect.wav", WorldPosition, volume: 0.6f, attenuation: 0.8f );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !LaserEnabled || !IsActive || !Owner.IsValid() || IsReloading )
		{
			HideLaser();
			return;
		}

		const float jitter = 0.00065f;
		var eye = Owner.EyeTransform;
		var forward = eye.Rotation.Forward
			+ eye.Rotation.Right * _laserRandom.Float( -jitter, jitter )
			+ eye.Rotation.Up * _laserRandom.Float( -jitter, jitter );
		var hit = TraceLineOfFire( new Ray( eye.Position, forward.Normal ), Ballistics.Range, 0 ).UseHitboxes().Run();
		CheckLaserHeadHit( hit );
		if ( Application.IsDedicatedServer ) return;

		if ( !hit.Hit )
		{
			HideLaser();
			return;
		}

		if ( !_laserDot.IsValid() && !CreateLaser() ) return;

		var distance = (int)eye.Position.Distance( hit.EndPosition );
		var frame = distance > 600 ? 2 : distance > 300 ? 1 : 0;
		_laserDot.Enabled = true;
		_laserDot.CurrentFrameIndex = System.Math.Min( frame, _laserDot.CurrentAnimation.Frames.Count - 1 );
		_laserDot.Size = _laserSpriteSize * (0.16f + distance * 0.0003f);
		var brightness = _laserRandom.Float( 240 - distance / 28, 240 - distance / 90 );
		_laserDot.Color = Color.White.WithAlpha( System.Math.Clamp( brightness / 255f, 0, 1 ) );
		_laserDot.WorldPosition = hit.EndPosition - forward * 0.5f;
		_laserLight.Enabled = true;
	}

	void CheckLaserHeadHit( SceneTraceResult hit )
	{
		if ( !Networking.IsHost || _nextLaserHeadCheck > 0 ) return;
		_nextLaserHeadCheck = 0.02f;
		if ( hit.Hitbox?.Tags.Has( "hitgroup_1" ) != true ) return;

		var npc = hit.GameObject?.GetComponentInParent<Npc>();
		var scientist = npc?.GetComponent<ScientistAppearance>();
		if ( npc is not BrutalVortigaunt && !scientist.IsValid() ) return;
		if ( Game.Random.Int( 0, 100 ) >= 30 ) return;

		if ( npc is BrutalVortigaunt vortigaunt ) vortigaunt.Dazzle();
		else scientist.Dazzle();
	}

	bool CreateLaser()
	{
		_laserDot = LaserSpot.Create( GameObject, ContentMount, "Desert Eagle laser" );
		if ( !_laserDot.IsValid() ) return false;

		_laserSpriteSize = _laserDot.Size;
		_laserDot.PlaybackSpeed = 0;
		_laserLight = _laserDot.GameObject.AddComponent<PointLight>();
		_laserLight.Radius = 6;
		_laserLight.LightColor = Color.Red;
		_laserLight.Shadows = false;
		return true;
	}

	void HideLaser()
	{
		if ( _laserDot.IsValid() ) _laserDot.Enabled = false;
		if ( _laserLight.IsValid() ) _laserLight.Enabled = false;
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }
}
