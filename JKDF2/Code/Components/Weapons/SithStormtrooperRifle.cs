using System;

namespace SithEngine;

[Title( "Stormtrooper Rifle" )]
[Category( "Sith Engine" )]
[Icon( "gps_fixed" )]
[Library( "sith_weapon_strifle" )]
public sealed class SithStormtrooperRifle : SithProjectileWeapon
{
	protected override string WeaponDisplayName => "Stormtrooper Rifle";
	protected override int WeaponSlot => 2;
	protected override int WeaponSlotOrder => 0;
	protected override string WeaponHoldType => WeaponHolds.Rifle;
	protected override string ViewModel3do => "strv.3do";
	protected override string WorldModel3do => "strg.3do";
	protected override string PickupModel3do => "strp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/energy.ammo";
	protected override int AmmoPerShot => 2;
	protected override bool AllowPartialLastShot => true;
	protected override int WeaponStartingAmmo => 24;

	protected override float WeaponPrimaryDelay => 0.2f;
	protected override bool WeaponPrimaryAutomatic => true;
	protected override float WeaponSecondaryDelay => WeaponPrimaryDelay;
	protected override bool WeaponSecondaryAutomatic => WeaponPrimaryAutomatic;
	protected override float WeaponDeployTime => 10f / 15f;

	protected override string MountSoundWav => "df_rif_ready.wav";
	protected override string DismountSoundWav => "putweaponaway01.wav";
	protected override string FireSoundWav => "trprsht2.wav";
	protected override string OutSoundWav => "trprout.wav";

	protected override Vector3 FireOffsetSith => new( 0.0168f, 0.1896f, 0f );
	protected override float SpreadPitchDegrees => 5f;
	protected override float SpreadYawDegrees => 5f;

	protected override string ProjectileModel3do => "str0.3do";
	protected override float ProjectileSpeedJku => 6f;
	protected override float ProjectileDamage => 30f;
	protected override float ProjectileMinDamage => 10f;
	protected override float ProjectileDamageDecayRate => 10f;
	protected override Color ProjectileGlowColor => new( 1f, 0.28f, 0.08f );
	protected override bool ProjectileDeflectableByMagSeal => true;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override void SecondaryAttack() => PrimaryAttack();
}
