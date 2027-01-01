using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Title( "Hostage" ), Category( "Condition Zero" )]
[NpcDefinition( "hostage_entity", "hostageA", MonsterClass.HumanPassive, 100, 10, 62, 200,
	Mount = "czero", Blood = BloodColor.Red, IdleSequence = "idle_1" )]
public sealed class ConditionZeroHostage : Hostage
{
	internal override string FollowSample => "hostage/huse/illfollow.wav";
}
