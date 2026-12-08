using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record ShockerSetup( string Mesh, string Ammo, int Reserve, float Draw, float Prep, float End, float Drain, float Gain,
	float Damage, float Accuracy, float PlayerReach, float NpcReach, Vector3 Offset, string StartSound, string LoopSound, string EndSound, string HitSound, string PawnLightning ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		float Duration( string clip ) => Clip.Load( $"mount://{mount}/{Mesh}/{clip}.anim" ).Duration;
		SoundEvent Sound( string path ) => GameResource.Load<SoundEvent>( $"mount://{mount}/{path}" );
		var weapon = root.AddComponent<Shocker>();
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{mount}/{Ammo}" );
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.DeployTime = Duration( "Load" ) / Draw;
		weapon.PrepTime = Weapon.FireTweenDuration + Duration( "Shoot1Prep" ) / Prep;
		weapon.EndTime = Weapon.FireTweenDuration + Duration( "Shoot1End" ) / End;
		weapon.DrainRate = Drain;
		weapon.RechargeRate = Gain;
		weapon.Damage = Damage;
		weapon.TraceDeviation = 500 * Accuracy * Units.InchesPerUnit;
		weapon.PlayerReach = PlayerReach * Units.InchesPerUnit;
		weapon.NpcReach = NpcReach * Units.InchesPerUnit;
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.StartSound = Sound( StartSound );
		weapon.EndSound = Sound( EndSound );
		weapon.ContactSound = Sound( HitSound );
		weapon.TargetEffect = GameObject.GetPrefab( $"mount://{mount}/{PawnLightning}" );
		weapon.Loop = root.AddComponent<SoundPointComponent>();
		weapon.Loop.Enabled = false;
		weapon.Loop.SoundEvent = Sound( LoopSound );
		return weapon;
	}
}
