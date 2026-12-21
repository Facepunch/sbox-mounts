namespace Quake.Mods.Hipnotic;

public sealed class Horn : BaseInventoryItem
{
	[Property] public string SoundPath { get; set; }
	[Property] public Doo OnPickup { get; set; }

	protected override bool OnCanPickup( BaseInventoryComponent inventory ) =>
		inventory.GetComponentInParent<PlayerController>().IsValid();

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !Networking.IsHost || inventory.GetComponentInParent<PlayerController>() is not { } player ) return false;
		MapAudio.Play( SoundPath, player.WorldPosition, attenuation: 0 );
		inventory.RunDoo( OnPickup, c => c.SetArgument( "user", player.GameObject ) );
		GameObject.Destroy();
		return false;
	}
}

internal sealed class HornPrefab( string game ) : BoxPickupPrefab( game, ModelFile, "Horn of Conjuring", Vector3.Up * 4 )
{
	internal const string ModelFile = "progs/horn.mdl";
	internal const string Item = "items/horn.prefab";

	protected override bool Configure( GameObject go, string directory )
	{
		var horn = go.AddComponent<Horn>();
		horn.DisplayName = go.Name;
		horn.SoundPath = Host.AssetPath( directory, "sound/hipitems/horn.wav", "vsnd" );
		return true;
	}
}
