using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record GrenadeSetup( string Mesh, string ThrownProjectile, string DroppedProjectile, string Ammo, int Reserve, float Draw, float Prep, float Charge, float Modifier,
	float Primary, float Alternate, float Reload, Vector3 FireOffset, Vector3 AltOffset, string ThrowSound, string ReleaseNotify, bool CookFuse, bool ImmediateNetworkDrop, string ChargeSound )
 : WeaponSetup
{
	internal string CatRound { get; init; }
	internal string PinSound { get; init; }
	internal GrenadeWeapon.ThrowCharge? NpcCharge { get; init; }
	public override GrenadeWeapon Create( GameObject root, string mount )
	{
		var path = $"mount://{mount}";
		Clip Load( string name ) => Clip.Load( $"{path}/{Mesh}/{name}.anim" );
		var weapon = root.AddComponent<GrenadeWeapon>();
		weapon.NpcCharge = NpcCharge;
		if ( CatRound is not null )
		{
			weapon.CatRound = GameObject.GetPrefab( $"{path}/entities/projectiles/{CatRound}.prefab" );
			weapon.PinSound = GameResource.Load<SoundEvent>( $"{path}/{PinSound}" );
		}
		var load = Load( "Load" ).Duration;
		weapon.DeployTime = load / Draw;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.PrimaryAutomatic = false;
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{ThrowSound}" );
		weapon.Preparation = Weapon.FireTweenDuration + Load( "Shoot1Prep" ).Duration / Prep;
		weapon.ChargeDuration = Weapon.FireTweenDuration + Load( "ShootDistance" ).Duration / Charge;
		weapon.ChargeModifier = Modifier;
		weapon.ReloadTime = Weapon.FireTweenDuration + load / Reload;
		if ( ChargeSound is not null )
		{
			weapon.ChargeSound = root.AddComponent<SoundPointComponent>();
			weapon.ChargeSound.Enabled = false;
			weapon.ChargeSound.SoundEvent = GameResource.Load<SoundEvent>( $"{path}/{ChargeSound}" );
			weapon.ChargeSound.SoundOverride = true;
		}
		weapon.Throw = Mode( ThrownProjectile, "Shoot1", Primary, FireOffset );
		weapon.ImmediateNetworkDrop = ImmediateNetworkDrop;
		weapon.DropMode = Mode( DroppedProjectile, "Shoot2", Alternate, AltOffset );
		if ( CookFuse ) weapon.FuseTime = weapon.Throw.Projectile.GetComponent<Grenade>().Fuse;
		return weapon;

		GrenadeWeapon.ThrowMode Mode( string projectile, string animation, float speed, Vector3 offset )
		{
			var clip = Load( animation );
			return new( GameObject.GetPrefab( $"{path}/entities/projectiles/{projectile}.prefab" ), offset.WithY( -offset.y ) * Units.InchesPerUnit,
				Base.AnimationNotify.TimeOf( clip, ReleaseNotify ) / speed, clip.Duration / speed + load / Reload );
		}
	}
}
