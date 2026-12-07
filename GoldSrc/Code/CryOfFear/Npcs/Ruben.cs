using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Ruben" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_ruben", "props/blandat/headcrab", MonsterClass.AlienPrey, 50, 12, 24, 164.48f,
	Mount = "cof", Attack = NpcAttack.Leap, Damage = 5, Range = 256, Blood = Npc.BloodColor.Red )]
public sealed class Ruben : Headcrab
{
	internal override float LeapTurnSpeed => 20;
	internal override float LeapRecovery => 0;
	internal override float LeapCooldown => 2;
	internal override IEnumerable<StudioSequence> ExtraSequences => Activities( Ranged );

	internal override void OnModelLoaded( ModelLoader loader )
	{
		base.OnModelLoaded( loader );
		EyeHeight = 20;
	}

	internal override void ApplyMapProperties( Bsp.Entity entity ) => Health = Definition.Health;
}
