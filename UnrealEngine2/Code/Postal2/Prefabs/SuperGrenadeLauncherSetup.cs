using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record SuperGrenadeLauncherSetup( string Mesh, string Ammo, int Reserve, Vector3 Offset, float Draw, float Fire, float Variation, float Prep,
	float LoadRate, float TraceDistance, float DistanceRatio, Vector2 ChargeRange, string SwitchSound, string FireSound, string LoadSound ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		string path = $"mount://{mount}";
		Clip Load( string name ) => Clip.Load( $"{path}/{Mesh}/{name}.anim" );
		var weapon = root.AddComponent<SuperGrenadeLauncher>();
		weapon.ArmedRound = GameObject.GetPrefab( $"{path}/entities/projectiles/Inventory/GrenadeProjectile.prefab" );
		weapon.UnarmedRound = GameObject.GetPrefab( $"{path}/entities/projectiles/Inventory/GrenadeAltProjectile.prefab" );
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.StartingAmmo = Reserve;
		weapon.UsesClips = false;
		weapon.LoadRate = LoadRate;
		weapon.MaxLoadTime = Load( "Shoot1Prep" ).Duration / Prep;
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.TraceDistance = TraceDistance * Units.InchesPerUnit;
		weapon.DistancePerSecond = DistanceRatio * Units.InchesPerUnit;
		weapon.ChargeRange = ChargeRange;
		weapon.SwitchSound = GameResource.Load<SoundEvent>( $"{path}/{SwitchSound}" );
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{FireSound}" );
		weapon.LoadSound = root.AddComponent<SoundPointComponent>();
		weapon.LoadSound.Enabled = false;
		weapon.LoadSound.SoundEvent = GameResource.Load<SoundEvent>( $"{path}/{LoadSound}" );
		weapon.DeployTime = Load( "Load" ).Duration / Draw;
		var shot = Load( "Shoot1" );
		weapon.PrimaryDelay = weapon.SecondaryDelay = shot.Duration / Fire;
		weapon.SpeedVariation = Variation / Fire;
		weapon.ReleaseDelay = Base.AnimationNotify.TimeOf( shot, "Notify_ShootLauncher" ) / Fire;
		return weapon;
	}
}
