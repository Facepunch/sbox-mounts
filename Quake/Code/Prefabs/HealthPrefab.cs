namespace Quake;

internal sealed class HealthPrefab( HealthBox box, string game ) : BoxPickupPrefab( game, box.Model, box.Title )
{
	protected override bool Configure( GameObject go, string directory )
	{
		var pickup = go.AddComponent<HealthPickup>();
		pickup.DisplayName = box.Title;
		pickup.Amount = box.Amount;
		pickup.SoundPath = Host.AssetPath( directory, $"sound/items/{box.Sound}.wav", "vsnd" );
		return true;
	}
}
