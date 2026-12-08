using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record ThrowableSetup( string Mesh, string Ammo, int Reserve, Vector3 Offset, float Draw, float Reload, float Primary,
	float Alternate, ThrowableSetup.Mode Throw, ThrowableSetup.Mode Drop, ThrowableSetup.CowHeadFlight? CowHead, bool HolsterWhenEmpty ) : WeaponSetup
{
	public record struct Mode( string Projectile, string Notify, string Sound, float MultiplayerScale = 1 );
	public record struct CowHeadFlight( float Speed, float Spin, float Variation, string IdleLoop );
	public float MaximumSpeedExtra => CowHead?.Variation ?? System.Math.Max( Throw.MultiplayerScale, Drop.MultiplayerScale ) - 1;

	public override ThrowableWeapon Create( GameObject root, string mount )
	{
		var path = $"mount://{mount}";
		ThrowableWeapon weapon;
		if ( CowHead is { } flight )
		{
			var head = root.AddComponent<CowHeadWeapon>();
			head.LaunchSpeed = flight.Speed;
			head.Spin = flight.Spin;
			head.ThrowVariation = flight.Variation;
			head.IdleLoop = root.AddComponent<SoundPointComponent>();
			head.IdleLoop.Enabled = false;
			head.IdleLoop.SoundEvent = GameResource.Load<SoundEvent>( $"{path}/{flight.IdleLoop}" );
			weapon = head;
		}
		else weapon = root.AddComponent<ScissorsWeapon>();
		var load = Clip.Load( $"{path}/{Mesh}/Load.anim" ).Duration;
		weapon.DeployTime = load / Draw;
		weapon.RedrawDuration = load / Reload;
		weapon.UsesClips = false;
		weapon.HolsterWhenEmpty = HolsterWhenEmpty;
		weapon.StartingAmmo = Reserve;
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.PrimaryThrow = LoadMode( "Shoot1", Primary, Throw );
		weapon.AlternateThrow = LoadMode( "Shoot2", Alternate, Drop );
		return weapon;

		ThrowableWeapon.ThrowMode LoadMode( string animation, float speed, Mode mode )
		{
			var clip = Clip.Load( $"{path}/{Mesh}/{animation}.anim" );
			return new( GameObject.GetPrefab( $"{path}/entities/projectiles/Inventory/{mode.Projectile}.prefab" ),
				mode.Sound is null ? null : SoundFile.Load( $"{path}/sounds/{mode.Sound}.vsnd" ), Base.AnimationNotify.TimeOf( clip, mode.Notify ) / speed,
				clip.Duration / speed, mode.MultiplayerScale );
		}
	}
}
