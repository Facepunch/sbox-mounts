using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record MeleeThrowSetup( bool Scythe, float PrepSpeed, float ReleaseSpeed, string ModelPath, float Speed, float Radius, Vector2 AlertSize, float Spin,
	float FlightInterval, int FlightIntervals, float FallAcceleration, float Damage, float MultiplayerDamage, float Momentum, string FlightSound, float SoundInterval, string WallSound, string BodySound, string BounceSound, string WakePath, string SparkPath, string SmokePath )
{
	public void Apply( WindupMeleeWeapon weapon, string mount, string mesh, float variation )
	{
		var path = $"mount://{mount}/models/{mesh}.vmdl";
		weapon.ThrowPrep = Clip.Load( $"{path}/PrepThrow.anim" ).Duration / PrepSpeed;
		weapon.ThrowVariation = variation / PrepSpeed;
		var clip = Clip.Load( $"{path}/Shoot2.anim" );
		weapon.ThrowContact = Base.AnimationNotify.TimeOf( clip, Scythe ? "NotifyScytheThrow" : "NotifySledgeThrow" ) / ReleaseSpeed;
		weapon.SecondaryDelay = clip.Duration / ReleaseSpeed;
		weapon.SparkPrefab = GameObject.GetPrefab( $"mount://{mount}/{SparkPath}" );
		weapon.SmokePrefab = GameObject.GetPrefab( $"mount://{mount}/{SmokePath}" );
		weapon.BounceSoundPath = $"mount://{mount}/sounds/{BounceSound}.vsnd";
		weapon.WakePrefab = GameObject.GetPrefab( $"mount://{mount}/{WakePath}" );
		weapon.FlightModel = Model.Load( $"mount://{mount}/models/{ModelPath}.vmdl" );
		weapon.FlightSoundPath = $"mount://{mount}/sounds/{FlightSound}.vsnd";
		weapon.ThrowWallSoundPath = $"mount://{mount}/sounds/{WallSound}.vsnd";
		weapon.ThrowBodySoundPath = $"mount://{mount}/sounds/{BodySound}.vsnd";
		weapon.FlightSoundInterval = SoundInterval;
		weapon.ThrowSpeed = Speed * Units.InchesPerUnit;
		weapon.AlertSize = AlertSize;
		weapon.ThrowRadius = Radius * Units.InchesPerUnit;
		weapon.Spin = Spin * (360f / 65536);
		weapon.FlightTime = FlightInterval * FlightIntervals;
		weapon.FlightInterval = FlightInterval;
		weapon.FallAcceleration = FallAcceleration * Units.InchesPerUnit;
		weapon.ThrowDamage = Damage;
		weapon.ThrowMultiplayerDamage = MultiplayerDamage;
		weapon.ThrowMomentum = Momentum * Units.InchesPerUnit;
	}
}
