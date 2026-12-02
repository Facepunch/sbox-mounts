using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Crossbow" ), Category( "Crack-Life" )]
[WeaponPickup( "crossbow", "bolts", 50, WeaponBucket.ShotgunOrPrecision, 2, SelectionBucket = 2, Weight = 10, Mount = "cracklife" )]
public sealed class Crossbow : CrackLifeCrossbow;

[Hide]
public abstract class CrackLifeCrossbow : ClassicCrossbow
{
	public override Ray AimRay => Owner.IsValid() ? OffsetLaunchRay( new Vector3( 0, 0, -2 ) ) : base.AimRay;

	internal override CrossbowBolt SpawnBolt( Ray ray, float speed )
	{
		if ( ContentMount is not { } mount || mount.FindMountPath( "models/crossbow_bolt.mdl" ) is not { } path ) return null;
		return NpcProjectile.Fire<CrossbowBolt>( Owner.GameObject, $"mount://{mount.Ident}/{path}.vmdl",
			50, null, ray.Position, ray.Forward, speed );
	}
}
