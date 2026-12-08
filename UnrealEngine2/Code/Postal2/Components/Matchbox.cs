namespace UnrealEngine2.Postal2.Weapons;

public sealed class Matchbox : MatchWeapon
{
	public override void PrimaryAttack() => StrikeMatch( true );
	public override void SecondaryAttack() => StrikeMatch( true );
}
