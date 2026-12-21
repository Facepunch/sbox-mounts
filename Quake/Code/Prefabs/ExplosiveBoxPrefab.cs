namespace Quake;

internal sealed class ExplosiveBoxPrefab( string game, string model, string title ) : BoxPrefab( game, model, title )
{
	internal static readonly (string Model, string Prefab, string Title)[] Types =
	[
		("maps/b_explob.bsp", "entities/explobox.prefab", "Explosive box"),
		("maps/b_exbox2.bsp", "entities/explobox2.prefab", "Small explosive box")
	];

	protected override bool ConfigureBox( GameObject go, string directory )
	{
		var box = go.AddComponent<ExplosiveBox>();
		box.Sound = Host.AssetPath( directory, "sound/weapons/r_exp3.wav", "vsnd" );
		box.Sprite = Host.AssetPath( directory, "progs/s_explod.spr", "sprite" );
		return true;
	}
}
