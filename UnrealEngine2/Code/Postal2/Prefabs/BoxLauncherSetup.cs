using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record BoxLauncherSetup( string Mesh, string Box, string SwitchSound, string Ammo, int Reserve, string Sound, Vector3 Offset, float Draw, float Fire, float Variation, string[] FireLines, string[] HitLines ) : WeaponSetup
{
	public override Weapon Create( GameObject root, string mount )
	{
		var path = $"mount://{mount}";
		var weapon = root.AddComponent<BoxLauncher>();
		weapon.FireLines = FireLines?.Select( line => LoadSpeech( mount, line ) ).ToArray();
		weapon.HitLines = HitLines?.Select( line => LoadSpeech( mount, line ) ).ToArray();
		weapon.SwitchSound = SoundFile.Load( $"{path}/sounds/{SwitchSound}.vsnd" );
		weapon.Box = GameObject.GetPrefab( $"{path}/{Box}" );
		weapon.WhiteMaterial = Material.Load( "materials/dev/primary_white.vmat" );
		weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"{path}/{Ammo}" );
		weapon.AttackSound = GameResource.Load<SoundEvent>( $"{path}/{Sound}" );
		weapon.UsesClips = false;
		weapon.StartingAmmo = Reserve;
		weapon.Offset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
		weapon.DeployTime = Clip.Load( $"{path}/{Mesh}/Load.anim" ).Duration / Draw;
		var shot = Clip.Load( $"{path}/{Mesh}/Shoot1.anim" );
		weapon.PrimaryDelay = shot.Duration / Fire;
		weapon.SpeedVariation = Variation / Fire;
		weapon.ReleaseDelay = Base.AnimationNotify.TimeOf( shot, "Notify_ShootLauncher" ) / Fire;
		return weapon;
	}
}
