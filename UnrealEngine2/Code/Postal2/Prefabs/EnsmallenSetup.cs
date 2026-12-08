using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record EnsmallenSetup( string Mesh, float Draw, float Speed, float Reach, Vector3 Offset, float Scale, float Duration, string Sound ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		float Seconds( string clip ) => Clip.Load( $"mount://{mount}/{Mesh}/{clip}.anim" ).Duration;
		var weapon = root.AddComponent<Ensmallen>();
		weapon.UsesAmmo = false;
		if ( Sound is not null ) weapon.AttackSound = GameResource.Load<SoundEvent>( $"mount://{mount}/{Sound}" );
		weapon.DeployTime = Seconds( "Load" ) / Draw;
		weapon.JabTime = Seconds( "Jab" ) / Speed;
		weapon.MissTime = Seconds( "Jab_finish" ) / Speed;
		weapon.InjectTime = Seconds( "Inject" ) / Speed;
		weapon.FinishTime = Seconds( "Inject_finish" ) / Speed;
		weapon.Reach = 2 * Reach * Units.InchesPerUnit;
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.TargetScale = Scale;
		weapon.ShrinkTime = Duration;
		return weapon;
	}
}
