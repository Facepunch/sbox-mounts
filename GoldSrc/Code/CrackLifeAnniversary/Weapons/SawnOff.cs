using GoldSrc.HalfLife;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Sawn-off Shotgun" ), Category( "Crack-Life: Anniversary" )]
[WeaponPickup( "sawnoff", "buckshot", 125, WeaponBucket.ShotgunOrPrecision, 3, SelectionBucket = 2, Weight = 15, Mount = "clanniversary" )]
public sealed class SawnOff : BulletWeapon
{
	bool _fullVolley;

	internal override int PlayerMuzzleFlash => 51;
	internal override Vector2 PelletSpread => Vector2.One * (_fullVolley ? 0.13053f : 0.08716f);
	internal override string WorldModelPath => "models/p_shotgun.mdl";
	internal override Vector3 WorldMuzzleOffset( bool hd ) => hd ? new( 28.55f, 2.55f, 4.75f ) : new( 24.5f, 2.5f, 4.55f );
	internal override int FreshPickupRounds => 20;
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	internal override float? IdleAfterShot => !_fullVolley ? 0.5f : Clip1 > 0 ? 6f : 0.2f;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Shotgun;
		ClipMaxSize = 4;
		PrimaryDelay = SecondaryDelay = 0.5f;
		SecondaryAutomatic = true;
		ReloadTime = 1.5f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 9, Pellets = 22, Range = 2048, Radius = 0 };
	}

	public override bool HasSecondaryAmmo() => !IsHeld || Clip1 >= 4;
	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override void PrimaryAttack() => FireShells( false );
	public override void SecondaryAttack() => FireShells( true );

	void FireShells( bool fullVolley )
	{
		if ( Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
		{
			PlayEmpty();
			return;
		}

		var shells = fullVolley ? 4 : Clip1 == 1 ? 1 : 2;
		if ( IsHeld && (Clip1 < shells || shells > 1 && !TakePrimaryAmmo( shells - 1 )) ) return;

		_fullVolley = fullVolley;
		Ballistics = Ballistics with { Pellets = fullVolley ? 38 : 22 };
		base.PrimaryAttack();
		SetNextFire( 0.5f );
		ReportShot( fullVolley );
	}

	public override void DryFire()
	{
		if ( CanReload() ) Reload();
		PlayEmpty();
	}

	void PlayEmpty()
	{
		PlaySample( "weapons/357_cock1.wav", 0.8f );
		SetNextFire( 0.15f );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ReportShot( bool fullVolley )
	{
		if ( !IsProxy && Owner is { ThirdPerson: false } )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( fullVolley ? -10 : -5, 0, 0 ) );
		EjectShells( 1, true );
		PlaySample( "weapons/sshotgun_shoot.wav", Game.Random.Float( fullVolley ? 0.98f : 0.95f, 1 ),
			((fullVolley ? 85 : 93) + Game.Random.Int( 0, 31 )) / 100f );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		PlaySample( "weapons/sshotgun_reload.wav" );
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }
}
