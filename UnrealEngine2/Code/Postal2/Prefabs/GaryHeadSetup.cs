using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record GaryHeadSetup( string Primary, string Alternate, string Mesh, string Draw, float DrawSpeed, AttackAnimations Animations, Vector3 Offset ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var weapon = root.AddComponent<GaryHeadWeapon>();
		weapon.UsesAmmo = false;
		weapon.Primary = GameObject.GetPrefab( $"mount://{mount}/{Primary}" );
		weapon.Alternate = GameObject.GetPrefab( $"mount://{mount}/{Alternate}" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.DeployTime = Clip.Load( $"mount://{mount}/{Mesh}/{Draw}.anim" ).Duration / DrawSpeed;
		weapon.PointDuration = Clip.Load( $"mount://{mount}/{Mesh}/Point.anim" ).Duration;
		weapon.PointSpeed = new( Animations.ShootSpeed, Animations.AlternateSpeed );
		weapon.Variation = Animations.ShootSpeedVariation;
		return weapon;
	}
}
