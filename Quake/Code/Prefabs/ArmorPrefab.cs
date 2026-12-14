namespace Quake;

internal sealed class ArmorPrefab( string game, Armor.Tier grade ) : BoxPickupPrefab( game, ArmorGrades.Model, $"{grade} armor", new Vector3( 0, 0, 28 ) )
{
	protected override bool Configure( GameObject go, string directory )
	{
		go.GetComponentInChildren<ModelRenderer>( true ).MaterialGroup = $"Skin {(int)grade}";
		var item = go.AddComponent<ArmorPickup>();
		item.DisplayName = go.Name;
		item.Grade = grade;
		item.SoundPath = Host.AssetPath( directory, "sound/items/armor1.wav", "vsnd" );
		return true;
	}
}
