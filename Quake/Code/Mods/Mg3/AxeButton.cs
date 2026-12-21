namespace Quake.Mods.Mg3;

[Hide]
public sealed class AxeButton : ShootableButton
{
	[Property] public bool Silent { get; set; }

	protected override bool Accepts( DamageInfo hit )
	{
		if ( !hit.Attacker.IsValid() ) return false;
		if ( hit.Attacker.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem is Axe or Hipnotic.Mjolnir ) return true;
		if ( !Silent && hit.Attacker.GetComponent<PlayerController>().IsValid() )
			MapSecrets.ShowMessage( "Strike the button with your axe.", hit.Attacker.Network.Owner );
		return false;
	}
}
