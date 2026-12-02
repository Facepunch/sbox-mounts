using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Chaingun" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "chaingun", "9mm", 250, WeaponBucket.Primary, 9, PickupModel = "w_weapon", PreviewModel = "v_chaingun", SelectionBucket = 2, Weight = 15, Mount = "bhl" )]
public sealed class Chaingun : BrutalFirearm
{
	const int RoundsPerVolley = 3;
	const float RifleBulletFraction = 0.35f;
	int _heat;
	int _heatLimit;
	TimeUntil _coolingTick;
	bool _needsTriggerRelease;
	bool _deployedBefore;
	bool _alternateShot;
	bool _drawTracer = true;

	bool IsSubmerged => Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid();

	internal override string WorldModelPath => "models/p_egon.mdl";
	internal override string DeploySequence => _deployedBefore ? "CHAINGUN_DEPLOY" : "CHAINGUN_FIRST_DEPLOY";
	internal override string ShotSequence => $"CHAINGUN_FIRE{Game.Random.Int( 1, 2 )}{(_alternateShot ? "_b" : "")}";
	internal override (string Name, float? Delay) IdleAnimation => ($"CHAINGUN_IDLE{Game.Random.Int( 1, 2 )}", Game.Random.Float( 10, 15 ));
	internal override int PlayerMuzzleFlash => 50;
	internal override float DeathmatchDamage => 12 * RifleBulletFraction;
	internal override Vector2 PelletSpread => Vector2.One * (IsSubmerged ? 0.0349f : Owner is { IsDucking: true } ? 0.05234f : 0.06976f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		UsesClips = false;
		StartingAmmo = 50;
		PrimaryDelay = 0.07f;
		PrimaryAutomatic = true;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 5 * RifleBulletFraction, Pellets = RoundsPerVolley, Range = 8192, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 22 );

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.61f : 2.32f;
		_heat = 0;
		_heatLimit = Game.Random.Int( 60, 100 );
		_coolingTick = 0;
		_needsTriggerRelease = false;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
	}

	protected override void Think()
	{
		base.Think();
		if ( !Input.Down( "attack1" ) ) _needsTriggerRelease = false;
		if ( _heat <= 0 || _coolingTick > 0 ) return;
		_heat = System.Math.Max( 0, _heat - (IsSubmerged ? 5 : 2) );
		_coolingTick = 1f;
	}

	public override bool CanPrimaryAttack() => !_needsTriggerRelease && base.CanPrimaryAttack();
	protected override bool WantsSecondaryAttack() => false;
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		var submerged = IsSubmerged;
		if ( _heatLimit > 0 && _heat >= _heatLimit )
		{
			_heat -= Game.Random.Int( 30, 50 );
			_needsTriggerRelease = true;
			DryFire();
			PlaySample( "weapons/overheat.wav", attenuation: 0.8f );
			SetNextFire( 0.5f );
			ViewModel?.GetComponent<StudioWeaponView>()?.Play( IdleAnimation.Name, idleAfter: Game.Random.Float( 1, 3 ) );
			return;
		}

		if ( submerged && Game.Random.Int( 0, 100 ) < 10 )
		{
			DryFire();
			SetNextFire( 0.25f );
			return;
		}

		// The last volley still fires three traces when the reserve holds only one or two rounds.
		if ( IsHeld && (!HasPrimaryAmmo() || !TakePrimaryAmmo( System.Math.Min( RoundsPerVolley, Ammo1 ) )) ) return;

		if ( !submerged ) ++_heat;
		var config = Ballistics;
		var ray = AimRay;
		var attacker = Attacker;
		var volley = new ShotEffect[RoundsPerVolley];
		for ( var i = 0; i < volley.Length; ++i )
		{
			var hit = BulletTrace( ray, config.Range, config.Radius ).Run();
			var damage = WeaponDamage.ForTarget( attacker, hit.GameObject, config.Damage, DeathmatchDamage );
			ShootBullet( hit, damage, config.Force );
			volley[i] = new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, NoEvents: i > 0 );
		}

		TimeSinceShoot = 0;
		ShootEffects( volley );
	}

	public override void DryFire()
	{
		base.DryFire();
		PlaySample( "weapons/357_cock1.wav", 0.8f );
	}

	internal override void PlayShotSound()
	{
		var firstPerson = !IsProxy && Owner is { ThirdPerson: false };
		PlaySample( firstPerson ? "weapons/chaingun_fire.wav" : "weapons/hks1_w.wav", attenuation: 0.8f,
			pitch: Game.Random.Int( 94, 104 ) * 0.01f );
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end )
	{
		if ( _drawTracer ) base.DrawShotTrail( start, end );
		_drawTracer = !_drawTracer;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents ) return;
		_alternateShot = !_alternateShot;
		EjectShells( 1, false, "models/shells.mdl" );
	}
}
