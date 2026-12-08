using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record UrethraSetup( string Mesh, string Ammo, int Reserve, float Draw, float Prep, float Fire, float End,
	float Drain, float Recharge, float Height, float Speed, float Lift, float Variance, string Effect, string Splash, string Steam, PuddleSetup Puddle,
	float Quantity, int Samples, float Interval, string Start, string Loop, string Stop ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		float Duration( string clip ) => Clip.Load( $"mount://{mount}/{Mesh}/{clip}.anim" ).Duration;
		SoundEvent Sound( string path ) => GameResource.Load<SoundEvent>( $"mount://{mount}/{path}" );
		var weapon = root.AddComponent<Urethra>();
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{mount}/{Ammo}" );
		weapon.StartingAmmo = Reserve;
		weapon.UsesClips = false;
		weapon.DeployTime = Duration( "Load" ) / Draw;
		weapon.PrepareTime = Weapon.FireTweenDuration + Duration( "Shoot1Prep" ) / Prep;
		weapon.CycleTime = Duration( "Shoot1" ) / Fire + Weapon.FireTweenDuration;
		weapon.EndTime = Duration( "Shoot1End" ) / End + Weapon.FireTweenDuration;
		weapon.DrainRate = Drain;
		weapon.RechargeRate = Recharge;
		weapon.Height = Height * Units.InchesPerUnit;
		weapon.Speed = Speed * Units.InchesPerUnit;
		weapon.Lift = Lift * Units.InchesPerUnit;
		weapon.Variance = Variance * Units.InchesPerUnit;
		weapon.StreamPrefab = GameObject.GetPrefab( $"mount://{mount}/{Effect}" );
		weapon.SplashPrefab = GameObject.GetPrefab( $"mount://{mount}/{Splash}" );
		weapon.SteamPrefab = GameObject.GetPrefab( $"mount://{mount}/{Steam}" );
		weapon.Pools = Puddle.Create( root, mount );
		weapon.ArcSamples = Samples;
		weapon.Quantity = Quantity;
		weapon.Acceleration = weapon.StreamPrefab.GetComponentInChildren<Base.StripRenderer>( true ).Effect.ForceDirection;
		weapon.DripInterval = Interval;
		weapon.StartSound = Sound( Start );
		weapon.EndSound = Sound( Stop );
		weapon.Loop = root.AddComponent<SoundPointComponent>();
		weapon.Loop.Enabled = false;
		weapon.Loop.SoundEvent = Sound( Loop );
		return weapon;
	}
}
