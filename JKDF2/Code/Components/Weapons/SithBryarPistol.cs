using System;

namespace SithEngine;

[Title( "Bryar Pistol" )]
[Category( "Sith Engine" )]
[Icon( "gps_fixed" )]
[Library( "sith_weapon_bryar" )]
public sealed class SithBryarPistol : SithProjectileWeapon
{
	protected override string WeaponDisplayName => "Bryar Pistol";
	protected override int WeaponSlot => 1;
	protected override int WeaponSlotOrder => 0;
	protected override string WeaponHoldType => WeaponHolds.Rifle;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override string ViewModel3do => "bryv.3do";
	protected override string WorldModel3do => "bryg.3do";
	protected override string PickupModel3do => "bryp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/energy.ammo";
	protected override int AmmoPerShot => 1;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 10;

	protected override float WeaponPrimaryDelay => 0.5f;
	protected override bool WeaponPrimaryAutomatic => true;
	protected override float WeaponSecondaryDelay => WeaponPrimaryDelay;
	protected override bool WeaponSecondaryAutomatic => WeaponPrimaryAutomatic;
	protected override float WeaponDeployTime => 13f / 15f;

	protected override string MountSoundWav => "df_bry_ready.wav";
	protected override string DismountSoundWav => "putweaponaway01.wav";
	protected override string FireSoundWav => "pistol-1.wav";
	protected override string OutSoundWav => "pistout1.wav";

	protected override Vector3 FireOffsetSith => new( 0.0135f, 0.1624f, 0f );
	protected override float SpreadPitchDegrees => 0f;
	protected override float SpreadYawDegrees => 0f;

	protected override string ProjectileModel3do => "bry0.3do";
	protected override float ProjectileSpeedJku => 4f;
	protected override float ProjectileDamage => 30f;
	protected override float ProjectileMinDamage => 10f;
	protected override float ProjectileDamageDecayRate => 15f;
	protected override Color ProjectileGlowColor => new( 1f, 0.35f, 0.08f );
	protected override bool ProjectileDeflectableByMagSeal => true;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override void SecondaryAttack() => PrimaryAttack();
}
