using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Combat Knife" ), Category( "Opposing Force" )]
[WeaponPickup( "knife", null, 0, WeaponBucket.Melee, 2, Mount = "opfor", SelectionBucket = 0, Weight = 0 )]
public sealed class Knife : OpposingForceMelee
{
	private int _swing, _hit;
	protected override float StrikeDamage => 10;

	internal override void Configure()
	{
		base.Configure();
		PrimaryDelay = 0.5f;
	}

	public override bool CanSecondaryAttack() => false;

	protected override void PrimaryStrike( SceneTraceResult hit )
	{
		if ( !hit.Hit )
		{
			var sequence = (_swing++ % 3) switch { 0 => "attack1miss", 1 => "attack2", _ => "attack3" };
			ResolveStrike( hit, 0, sequence, $"knife{Game.Random.Int( 1, 3 )}", 0 );
			SetNextPrimaryFire( 0.5f );
			return;
		}

		var back = Networking.MaxPlayers > 1 && Holder is PlayerController attacker &&
			hit.GameObject?.GetComponentInParent<PlayerController>() is { } victim &&
			Rotation.FromYaw( attacker.EyeAngles.yaw ).Forward.Dot( Rotation.FromYaw( victim.EyeAngles.yaw ).Forward ) > 0;
		var reaction = StruckFlesh( hit ) ? "flesh" : "wall";
		ResolveStrike( hit, back ? StrikeDamage * 100 : StrikeDamage,
			(_hit++ & 1) == 0 ? "attack2hit" : "attack3hit", $"knife_hit_{reaction}{Game.Random.Int( 1, 2 )}", 0.2f,
			back ? new TagSet( ["club", "nevergib"] ) : null );
		SetNextPrimaryFire( 0.25f );
	}
}
