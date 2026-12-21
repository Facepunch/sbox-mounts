namespace Quake;

public abstract class MonsterAttack : BaseCombatWeapon
{
	internal const string Windup = "quake.attack.windup";

	public override void PrimaryAttack() => PostWeaponEvent( Windup );
}
