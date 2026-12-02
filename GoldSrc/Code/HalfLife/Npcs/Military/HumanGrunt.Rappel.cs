namespace GoldSrc.HalfLife;

public partial class HumanGrunt
{
	internal override bool CanShootFromRope => !GunDropped && Ammo > 0;

	internal const string DeploymentPrefab = "mount://hl1/entities/npcs/monster_human_grunt.prefab";

	internal static HumanGrunt Deploy( Vector3 start, Rotation rotation )
		=> DeployRappelling<HumanGrunt>( DeploymentPrefab, new Transform( start, rotation ) );
}
