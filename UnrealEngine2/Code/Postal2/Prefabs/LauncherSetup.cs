using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record LauncherSetup( string Mesh, string Projectile, string Ammo, int Reserve, int InitialCost, float FuelRate,
	float ChargeModifier, float Draw, float Prep, float Fire, Vector3 Offset, string FuelingSound, string Seeker, string TraditionalSeeker, string TraditionalSound, string ModernSound, string SeekerSound, int SeekerFuelMultiplier, float TraceDistance, bool CatRider ) : WeaponSetup
{
	internal static string RiderPath( string projectile ) => System.IO.Path.ChangeExtension( projectile, null ) + "_cat.prefab";

	public override LauncherWeapon Create( GameObject root, string mount )
	{
		var path = $"mount://{mount}";
		Clip Load( string name ) => Clip.Load( $"{path}/{Mesh}/{name}.anim" );
		var weapon = root.AddComponent<LauncherWeapon>();
		weapon.Projectile = GameObject.GetPrefab( $"{path}/{Projectile}" );
		weapon.Seeker = GameObject.GetPrefab( $"{path}/{Seeker}" );
		weapon.TraditionalSeeker = GameObject.GetPrefab( $"{path}/{TraditionalSeeker}" );
		if ( CatRider )
		{
			GameObject Rider( string prefab ) => GameObject.GetPrefab( $"{path}/{RiderPath( prefab )}" );
			weapon.CatProjectile = Rider( Projectile );
			weapon.CatSeeker = Rider( Seeker );
			weapon.TraditionalCatSeeker = Rider( TraditionalSeeker );
		}
		weapon.TraditionalSound = GameResource.Load<SoundEvent>( $"{path}/{TraditionalSound}" );
		weapon.ModernSound = GameResource.Load<SoundEvent>( $"{path}/{ModernSound}" );
		weapon.SeekerSoundPath = $"{path}/sounds/{SeekerSound}.vsnd";
		weapon.SeekerFuelMultiplier = SeekerFuelMultiplier;
		weapon.TraceDistance = TraceDistance * Units.InchesPerUnit;
		weapon.FuelingSound = root.AddComponent<SoundPointComponent>();
		weapon.FuelingSound.Enabled = false;
		weapon.FuelingSound.SoundEvent = GameResource.Load<SoundEvent>( $"{path}/{FuelingSound}" );
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.InitialCost = InitialCost;
		weapon.FuelRate = FuelRate;
		weapon.ChargeModifier = ChargeModifier;
		weapon.MaxCharge = Load( "Shoot1Prep" ).Duration / Prep;
		var shot = Load( "Shoot1" );
		weapon.ReleaseDelay = Base.AnimationNotify.TimeOf( shot, "Notify_ShootLauncher" ) / Fire;
		weapon.PrimaryDelay = shot.Duration / Fire;
		weapon.DeployTime = Load( "Load" ).Duration / Draw;
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		return weapon;
	}
}
