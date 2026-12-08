using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record CanisterLauncherSetup( string Mesh, string Projectile, string Ammo, int Reserve, string Sound, Vector3 Offset,
	float Draw, float Primary, float Alternate, float Reload, float SpeedVariation, string AlternateProjectile = null, string AlternateSound = null ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var path = $"mount://{mount}";
		Clip Sequence( string name ) => Clip.Load( $"{path}/{Mesh}/{name}.anim" );
		bool plague = AlternateProjectile is not null;
		CanisterLauncher weapon = plague ? root.AddComponent<PlagueLauncher>() : root.AddComponent<NapalmLauncher>();
		if ( plague )
		{
			weapon.AlternateCanister = GameObject.GetPrefab( $"{path}/{AlternateProjectile}" );
			weapon.AlternateSound = GameResource.Load<SoundEvent>( $"{path}/{AlternateSound}" );
		}
		weapon.Canister = GameObject.GetPrefab( $"{path}/{Projectile}" );
		weapon.UsesClips = false;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.StartingAmmo = Reserve;
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{Sound}" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.DeployTime = Sequence( "Load" ).Duration / Draw;
		var primary = Sequence( "Shoot1" );
		var alternate = Sequence( "Shoot2" );
		weapon.SpeedVariation = SpeedVariation;
		var notify = plague ? "Notify_ShootPlague" : "Notify_ShootNapalm";
		weapon.ReleaseTimes = new( Base.AnimationNotify.TimeOf( primary, notify ) / Primary,
			Base.AnimationNotify.TimeOf( alternate, notify ) / Alternate );
		weapon.ShotTimes = new( primary.Duration / Primary, alternate.Duration / Alternate );
		float reload = Sequence( "Shoot1Unload" ).Duration / Reload;
		weapon.ReloadTimes = new( Weapon.FireTweenDuration + reload, Weapon.FireTweenDuration + (plague ? Sequence( "Shoot2Unload" ).Duration / Reload : reload) );
		weapon.PrimaryDelay = Weapon.FireTweenDuration + weapon.ShotTimes.x + weapon.ReloadTimes.x;
		weapon.SecondaryDelay = Weapon.FireTweenDuration + weapon.ShotTimes.y + weapon.ReloadTimes.y;
		return weapon;
	}
}
