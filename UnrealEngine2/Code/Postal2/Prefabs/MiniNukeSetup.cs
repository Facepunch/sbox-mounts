using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record MiniNukeSetup( string Mesh, string Ammo, int Reserve, float Draw, float Fire, float Variation, Vector3 Offset, float TraceDistance,
	int SeekerFuelMultiplier, string SeekerSound, string FireSound ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		string path = $"mount://{mount}";
		var weapon = root.AddComponent<MiniNukeLauncher>();
		var shot = Clip.Load( $"{path}/{Mesh}/Shoot1.anim" );
		weapon.DeployTime = Clip.Load( $"{path}/{Mesh}/Load.anim" ).Duration / Draw;
		weapon.SpeedVariation = Variation / Fire;
		weapon.PrimaryDelay = weapon.SecondaryDelay = shot.Duration / Fire;
		weapon.ReleaseDelay = Base.AnimationNotify.TimeOf( shot, "Notify_ShootLauncher" ) / Fire;
		weapon.Projectile = GameObject.GetPrefab( $"{path}/entities/projectiles/AWPStuff/NukeProjectile.prefab" );
		weapon.Seeker = GameObject.GetPrefab( $"{path}/entities/projectiles/AWPStuff/NukeSeekingProjectile.prefab" );
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{FireSound}" );
		weapon.SeekerSoundPath = $"{path}/sounds/{SeekerSound}.vsnd";
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.TraceDistance = TraceDistance * Units.InchesPerUnit;
		weapon.SeekerFuelMultiplier = SeekerFuelMultiplier;
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		return weapon;
	}
}
