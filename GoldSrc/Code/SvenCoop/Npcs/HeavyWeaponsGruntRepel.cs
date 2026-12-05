using GoldSrc.HalfLife;

namespace GoldSrc.SvenCoop;

[Title( "Rappelling Heavy Weapons Grunt" ), Category( "Sven Co-op" )]
[NpcDefinition( "monster_hwgrunt_repel", "hwgrunt", MonsterClass.HumanMilitary, 0, 0, 0, 0,
	Mount = "svencoop", IdleSequence = Npc.RappelSequence )]
public sealed class HeavyWeaponsGruntRepel : GruntRepel
{
	public HeavyWeaponsGruntRepel() => GruntPrefab = HeavyWeaponsGrunt.Prefab;

	internal override void ConfigureGrunt( Npc grunt, Bsp.Entity entity )
	{
		if ( grunt is not HeavyWeaponsGrunt heavy ) return;
		heavy.DisableMinigunDrop = (entity.GetInt( "weapons" ) & 256) != 0 ||
			entity.GetInt( "disable_minigun_drop" ) != 0;
		heavy.ApplyMapModel( entity );
		if ( entity.GetFloat( "health" ) > 0 ) heavy.Health = entity.GetFloat( "health" );
	}
}
