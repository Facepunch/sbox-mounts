using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Scientist" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_scientist", "scientist", MonsterClass.HumanPassive, 20, 16, 72, 105,
	Mount = "bhl", Gibs = GibSet.Human, Blood = BloodColor.Red )]
public sealed class BrutalScientist : Scientist
{
	internal override int EffectiveBody => ScientistAppearance.Head( this );
	internal override int EffectiveSkin => 0;
	internal override float VoicePitch => ScientistAppearance.Family( this ) switch { 0 => 1.07f, 2 => 0.93f, _ => 1 };

	internal override void ApplyEquipment() => ScientistAppearance.Apply( this, EquipmentDrawn );

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		if ( GetComponent<ScriptedActor>()?.PlayingDeath == true ) hit.Cancelled = true;
		else base.ModifyDamage( hit );
	}
}
