namespace Source1.L4d2;

[Hide]
public sealed class SurvivorShove : L4d.SurvivorShove
{
	protected override bool TryShove( Weapon weapon, float interval ) =>
		!weapon.Owner.IsValid() || weapon.Owner.GetOrAddComponent<ShoveFatigue>().TryShove( weapon, interval );
}
