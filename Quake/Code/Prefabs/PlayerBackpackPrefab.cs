namespace Quake;

internal sealed class PlayerBackpackPrefab( string game )
	: BoxPickupPrefab( game, GruntPrefab.BackpackModel, "Player backpack", Vector3.Up * 28 )
{
	internal const string Item = "items/player_backpack.prefab";

	protected override bool Configure( GameObject go, string directory )
	{
		var pack = go.AddComponent<PlayerBackpack>();
		pack.DisplayName = "Backpack";
		pack.Pools = Ammo.Types.Select( ammo => GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/{ammo.Pool}" ) ).ToArray();
		pack.Sound = Host.AssetPath( game, "sound/weapons/lock4.wav", "vsnd" );
		return pack.Pools.All( pool => pool is not null );
	}
}
