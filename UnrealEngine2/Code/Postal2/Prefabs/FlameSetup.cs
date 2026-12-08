using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record FlameSetup( string Mesh, string Projectile, Vector3 Offset, string Ammo, int Reserve, float Draw, float Prep, float Fire, float End,
	float Variation, float Drain, string StartSound, string LoopSound, string EndSound ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		string path = $"mount://{mount}";
		float Duration( string name ) => Clip.Load( $"{path}/{Mesh}/{name}.anim" ).Duration;
		SoundEvent Sound( string name ) => GameResource.Load<SoundEvent>( $"{path}/{name}" );
		var weapon = root.AddComponent<Flamethrower>();
		weapon.Projectile = GameObject.GetPrefab( $"{path}/{Projectile}" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.DeployTime = Duration( "Load" ) / Draw;
		weapon.PrepTime = Weapon.FireTweenDuration + Duration( "Shoot1Prep" ) / Prep;
		weapon.FireTime = Duration( "Shoot1" ) / Fire;
		weapon.EndTime = Weapon.FireTweenDuration + Duration( "Shoot1End" ) / End;
		weapon.Variation = Variation;
		weapon.Drain = Drain;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.StartSound = Sound( StartSound );
		weapon.EndSound = Sound( EndSound );
		weapon.Loop = root.AddComponent<SoundPointComponent>();
		weapon.Loop.Enabled = false;
		weapon.Loop.SoundEvent = Sound( LoopSound );
		return weapon;
	}
}
