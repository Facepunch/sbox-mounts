using GoldSrc.HalfLife;

namespace GoldSrc.SvenCoop;

[Title( "Rappelling Robot Grunt" ), Category( "Sven Co-op" )]
[NpcDefinition( "monster_robogrunt_repel", "rgrunt", MonsterClass.Machine, 0, 0, 0, 0, Mount = "svencoop" )]
public sealed class RoboGruntRepel : GruntRepel
{
	public RoboGruntRepel() => GruntPrefab = RoboGrunt.Prefab;

	internal override void ConfigureGrunt( Npc grunt, Bsp.Entity entity )
	{
		if ( grunt is not RoboGrunt robot ) return;
		robot.ApplyMapProperties( entity );
		robot.ApplyMapModel( entity );
		if ( entity.GetFloat( "health" ) > 0 ) robot.Health = entity.GetFloat( "health" );
	}
}
