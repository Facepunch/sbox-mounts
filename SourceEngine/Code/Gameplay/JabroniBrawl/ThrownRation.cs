namespace Source1.JabroniBrawl;

[Hide]
public sealed class ThrownRation : ThrownPickup
{
	internal const string PackModel = "models/jb/ration.mdl";
	const float HealthRestored = 40;

	protected override float Lifetime => 120;
	protected override string PickupSound => "JB.PickupHealth";

	protected override bool Collect( PlayerController player )
	{
		if ( Npcs.HealthOf( player.GameObject ) is not { Health: > 0 } health || health.Health >= health.MaxHealth ) return false;
		health.Health = System.MathF.Min( health.MaxHealth, health.Health + HealthRestored );
		return true;
	}
}
