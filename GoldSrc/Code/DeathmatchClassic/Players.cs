using GoldSrc.HalfLife;

namespace GoldSrc.DeathmatchClassic;

[Title( "Deathmatch Player" ), Category( "Deathmatch Classic" )]
[NpcDefinition( "dmc_gordon", "player", MonsterClass.HumanMilitary, 100, 16, 72, 320,
	Mount = "dmc", Attack = NpcAttack.Bullet, AttackSequence = "2handshoot", Damage = 4, Range = 2048, Blood = BloodColor.Red )]
public sealed class Gordon : ArmedPlayerNpc
{
	internal override string HeldModel => "p_shot";
	internal override string FireSound => "weapons/guncock.wav";
	internal override float? AttackInterval => 0.5f;
	internal override int Pellets => 6;
	internal override float Spread => 0.04f;
}
