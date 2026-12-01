using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Sitting Scientist" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_sitting_scientist", "scientist", MonsterClass.HumanPassive, 50, 14, 36, 0,
	Mount = "bhl", Movement = NpcMovement.Stationary, IdleSequence = "sitlookleft", Gibs = GibSet.Human, Blood = BloodColor.Red )]
public sealed class BrutalSittingScientist : SittingScientist
{
	internal override int EffectiveBody => ScientistAppearance.Head( this );
	internal override int EffectiveSkin => ScientistAppearance.Family( this ) == 2 ? 13 : 0;
	internal override float VoicePitch => 1;

	internal override void ApplyEquipment() => ScientistAppearance.Apply( this, holdingNeedle: false );
}
