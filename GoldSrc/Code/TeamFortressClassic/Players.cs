using GoldSrc.HalfLife;

namespace GoldSrc.TeamFortressClassic;

[Hide]
public abstract class Shotgunner : ArmedPlayerNpc
{
	internal override string HeldModel => "p_shotgun";
	internal override string FireSound => "weapons/shotgn2.wav";
	internal override float? AttackInterval => 0.7f;
	internal override int Pellets => 14;
	internal override float Spread => 0.04f;
}

[Title( "Soldier" ), Category( "Team Fortress Classic" )]
[NpcDefinition( "tfc_soldier", "player/soldier/soldier", MonsterClass.HumanMilitary, 100, 16, 72, 240,
	Mount = "tfc", Attack = NpcAttack.Bullet, AttackSequence = "2handshoot", Damage = 4, Range = 2048, Blood = BloodColor.Red )]
public sealed class Soldier : Shotgunner;

[Title( "Engineer" ), Category( "Team Fortress Classic" )]
[NpcDefinition( "tfc_engineer", "player/engineer/engineer", MonsterClass.HumanMilitary, 80, 16, 72, 300,
	Mount = "tfc", Attack = NpcAttack.Bullet, AttackSequence = "2handshoot", Damage = 4, Range = 2048, Blood = BloodColor.Red )]
public sealed class Engineer : Shotgunner;
