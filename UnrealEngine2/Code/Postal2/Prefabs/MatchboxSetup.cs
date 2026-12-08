using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record MatchboxSetup( string Mesh, string Projectile, Vector3 Offset, float Draw, float Speed ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var weapon = root.AddComponent<Matchbox>();
		weapon.UsesAmmo = false;
		Configure( weapon, mount, "Shoot1" );
		return weapon;
	}

	internal void Configure( MatchWeapon weapon, string mount, string clip )
	{
		var model = $"mount://{mount}/{Mesh}";
		var strike = Clip.Load( $"{model}/{clip}.anim" );
		weapon.DeployTime = Clip.Load( $"{model}/Load.anim" ).Duration / Draw;
		weapon.StrikeDuration = Weapon.FireTweenDuration + strike.Duration / Speed;
		weapon.Release = Weapon.FireTweenDuration + Base.AnimationNotify.TimeOf( strike, "Notify_LightMatch" ) / Speed;
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.Projectile = GameObject.GetPrefab( $"mount://{mount}/{Projectile}" );
	}
}
