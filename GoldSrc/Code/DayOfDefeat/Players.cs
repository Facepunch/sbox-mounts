using GoldSrc.HalfLife;

namespace GoldSrc.DayOfDefeat;

[Title( "Axis Rifleman" ), Category( "Day of Defeat" )]
[NpcDefinition( "dod_axis", "player/axis-inf/axis-inf", MonsterClass.HumanMilitary, 100, 16, 72, 200,
	Mount = "dod", Attack = NpcAttack.Bullet, AttackSequence = "stand_bolt_shoot", Damage = 160, Range = 8192, Blood = BloodColor.Red )]
public sealed class Axis : ArmedPlayerNpc
{
	internal override string HeldModel => "p_k98";
	internal override string FireSound => "weapons/kar_shoot.wav";
	internal override float? AttackInterval => 1.6f;
}

[Title( "US Rifleman" ), Category( "Day of Defeat" )]
[NpcDefinition( "dod_allies", "player/us-inf/us-inf", MonsterClass.PlayerAlly, 100, 16, 72, 200,
	Mount = "dod", Attack = NpcAttack.Bullet, AttackSequence = "stand_rifle_shoot", Damage = 120, Range = 8192, Blood = BloodColor.Red )]
public sealed class Allies : ArmedPlayerNpc
{
	internal override string HeldModel => "p_garand";
	internal override string FireSound => "weapons/garand_shoot.wav";
}

[Title( "British Rifleman" ), Category( "Day of Defeat" )]
[NpcDefinition( "dod_british", "player/brit-inf/brit-inf", MonsterClass.PlayerAlly, 100, 16, 72, 200,
	Mount = "dod", Attack = NpcAttack.Bullet, AttackSequence = "stand_bolt_shoot", Damage = 160, Range = 8192, Blood = BloodColor.Red )]
public sealed class British : ArmedPlayerNpc
{
	internal override string HeldModel => "p_enfield";
	internal override string FireSound => "weapons/enfield_shoot.wav";
	internal override float? AttackInterval => 1.65f;
}
