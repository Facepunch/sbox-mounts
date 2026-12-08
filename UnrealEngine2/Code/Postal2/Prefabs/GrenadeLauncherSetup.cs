using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record GrenadeLauncherSetup( string Mesh, string Round, string CatRound, string BouncingCatRound, string Ammo, int Reserve, string Sound, float Draw, float Fire,
	float DualFire, Vector3 Offset, float Speed, float TossZ, float ThrowMod ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var weapon = root.AddComponent<GrenadeLauncher>();
		string path = $"mount://{mount}";
		var draw = Clip.Load( $"{path}/{Mesh}/Load.anim" );
		var fire = Clip.Load( $"{path}/{Mesh}/Shoot1.anim" );
		weapon.DeployTime = Base.AnimationNotify.TimeOf( draw, "Notify_GoIdle" ) / Draw;
		weapon.PrimaryDelay = weapon.SecondaryDelay = fire.Duration / Fire;
		weapon.DualCycle = Weapon.FireTweenDuration + Clip.Load( $"{path}/{Mesh}/DualFire.anim" ).Duration / DualFire;
		weapon.EmptyCycle = Base.AnimationNotify.TimeOf( fire, "Notify_SkipReload" ) / Fire;
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{Sound}" );
		weapon.Round = GameObject.GetPrefab( $"{path}/{Round}" );
		weapon.CatRound = GameObject.GetPrefab( $"{path}/entities/projectiles/{CatRound}.prefab" );
		weapon.BouncingCatRound = GameObject.GetPrefab( $"{path}/entities/projectiles/{BouncingCatRound}.prefab" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.OwnerVelocityScale = ThrowMod;
		weapon.Speed = Speed * Units.InchesPerUnit;
		weapon.TossZ = TossZ * Units.InchesPerUnit;
		return weapon;
	}
}
