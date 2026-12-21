namespace Quake.Mods.Copper;

public sealed class ArmorSuit : MapPickup
{
	[Property] public Armor.Tier Grade { get; set; }
	[Property] public string Sound { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory )
	{
		if ( !base.OnCanPickup( inventory ) ) return false;
		var armor = inventory.GetComponentInParent<PlayerController>().GetComponent<Armor>();
		if ( !armor.IsValid() ) return true;
		return (Grade, armor.Grade) switch
		{
			(Armor.Tier.Green, Armor.Tier.Red) => armor.Points <= 40,
			(Armor.Tier.Green, Armor.Tier.Yellow) => armor.Points <= 60,
			(Armor.Tier.Yellow, Armor.Tier.Red) => armor.Points <= 100,
			_ => Grade.Capacity() > armor.Points
		};
	}

	protected override bool GiveTo( BaseInventoryComponent inventory )
	{
		var player = inventory.GetComponentInParent<PlayerController>();
		player.GetOrAddComponent<Armor>().Equip( Grade );
		if ( Sound is not null ) MapAudio.Play( Sound, player.WorldPosition );
		return true;
	}

	internal static float Absorption( Armor.Tier grade ) =>
		grade switch { Armor.Tier.Red => 0.7f, Armor.Tier.Yellow => 0.5f, _ => 0.3f };

	internal static int SavedDamage( Armor.Tier grade, float damage )
	{
		float exact = Absorption( grade ) * damage;
		int whole = (int)System.MathF.Floor( exact );
		return whole + (Game.Random.Float() < exact - whole ? 1 : 0);
	}
}
