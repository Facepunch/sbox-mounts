using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record GasCanSetup( MatchboxSetup Match, string Ammo, int Reserve, float Prep, float End, float Drain,
	Rotation Rotation, float Speed, float Lift, string Effect, string Splash, int Samples, float Interval, string Trail, PuddleSetup Puddle, string StartSound, string LoopSound, string EndSound ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var can = root.AddComponent<GasCan>();
		Match.Configure( can, mount, "Shoot2" );
		float Seconds( string clip ) => Clip.Load( $"mount://{mount}/{Match.Mesh}/{clip}.anim" ).Duration;
		SoundEvent Sound( string path ) => GameResource.Load<SoundEvent>( $"mount://{mount}/{path}" );
		can.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{mount}/{Ammo}" );
		can.UsesClips = false;
		can.StartingAmmo = Reserve;
		can.PrepTime = Weapon.FireTweenDuration + Seconds( "Shoot1Prep" ) / Prep;
		can.EndTime = Weapon.FireTweenDuration + Seconds( "Shoot1End" ) / End;
		can.DrainRate = Drain;
		can.Nozzle = Rotation;
		can.Speed = Speed * Units.InchesPerUnit;
		can.Lift = Lift * Units.InchesPerUnit;
		can.StreamPrefab = GameObject.GetPrefab( $"mount://{mount}/{Effect}" );
		can.SplashPrefab = GameObject.GetPrefab( $"mount://{mount}/{Splash}" );
		can.TrailPrefab = GameObject.GetPrefab( $"mount://{mount}/{Trail}" );
		can.Pools = Puddle.Create( root, mount );
		can.ArcSamples = Samples;
		can.DripInterval = Interval;
		can.Acceleration = can.StreamPrefab.GetComponentInChildren<Base.StripRenderer>( true ).Effect.ForceDirection;
		can.StartSound = Sound( StartSound );
		can.EndSound = Sound( EndSound );
		can.Loop = root.AddComponent<SoundPointComponent>();
		can.Loop.Enabled = false;
		can.Loop.SoundEvent = Sound( LoopSound );
		return can;
	}
}
