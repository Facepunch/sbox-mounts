namespace Quake.Mods.Mg3;

public sealed class ArmorShard : ArmorPickup
{
	protected override bool CanEquip( Armor armor ) => !armor.IsValid() || armor.Points < Armor.Tier.Red.Capacity();

	protected override void Equip( Armor armor ) =>
		armor.Equip( armor.Points > 0 ? armor.Grade : Armor.Tier.Green, armor.Points + 5 );
}

internal sealed class ArmorShardPrefab( string game ) : BoxPickupPrefab( game, ModelFile, "Armor shard", Vector3.Up * 28 )
{
	internal const string ModelFile = "progs/armorshard.mdl";
	internal const string Item = "items/armor_shard.prefab";

	protected override bool Configure( GameObject go, string directory )
	{
		var shard = go.AddComponent<ArmorShard>();
		shard.DisplayName = go.Name;
		shard.SoundPath = Host.AssetPath( directory, "sound/items/armor1.wav", "vsnd" );
		return true;
	}
}
