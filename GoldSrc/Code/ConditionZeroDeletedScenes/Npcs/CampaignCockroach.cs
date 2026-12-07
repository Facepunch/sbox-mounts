using GoldSrc.HalfLife;

namespace GoldSrc.ConditionZeroDeletedScenes;

[Title( "Cockroach" ), Category( "Condition Zero Deleted Scenes" )]
[NpcDefinition( "monster_cockroach", "roach", MonsterClass.Insect, 1, 1, 2, 116, Mount = "czeror", Blood = BloodColor.Yellow )]
public sealed class CampaignCockroach : CockroachNpc
{
	internal override (string Sample, float Volume) SquashSound() => ("roach/rch_smash", 0.7f);
}
