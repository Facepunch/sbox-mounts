namespace Quake.Mods.Copper;

public sealed class HealthBox : MapPickup
{
	[Property] public int Amount { get; set; }
	[Property] public bool Overheal { get; set; }
	[Property] public bool Deathmatch { get; set; }
	[Property] public string Sound { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		base.OnCanPickup( inventory ) && CampaignLoadout.Vitals( inventory.GetComponentInParent<PlayerController>() ) is { } health
		&& health.Health < (Overheal ? 250 : health.MaxHealth);

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		var collector = inventory.GetComponentInParent<PlayerController>();
		if ( !Heal( collector, Amount, Overheal ) ) return false;
		if ( Overheal && (Cooperative || (!Deathmatch && CampaignLoadout.IsMultiplayer)) )
			foreach ( var ally in Scene.GetAllComponents<PlayerController>() )
				if ( ally != collector ) Heal( ally, 100, false );
		return true;
	}

	private bool Heal( PlayerController player, int amount, bool overheal )
	{
		if ( CampaignLoadout.Vitals( player ) is not { Health: > 0 } health ) return false;
		float add = System.MathF.Floor( System.MathF.Min( amount, (overheal ? 250 : health.MaxHealth) - health.Health ) );
		if ( add <= 0 ) return false;
		health.Health += add;
		player.GetOrAddComponent<PlayerHealth>().Healed( overheal );
		if ( Sound is not null ) MapAudio.Play( Sound, player.WorldPosition );
		return true;
	}
}
