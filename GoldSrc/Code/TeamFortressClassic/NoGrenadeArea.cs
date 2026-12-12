using GoldSrc.HalfLife;

namespace GoldSrc.TeamFortressClassic;

[Hide]
public sealed class NoGrenadeArea : GoldSrc.Maps.MapEntity
{
	[Property] public BBox Bounds { get; set; }

	internal static bool TryFizzle( Scene scene, Vector3 position )
	{
		if ( !scene.GetAllComponents<NoGrenadeArea>().Any( area => area.Bounds.Contains( area.WorldTransform.PointToLocal( position ) ) ) )
			return false;

		ShowFlare( position );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowFlare( Vector3 position )
	{
		if ( Sandbox.Mounting.Directory.Get( "tfc" ) is TeamFortressClassicMount mount )
			Blast.SpriteEffect( "TFC grenade fizzle", "xflare1", position, 0.25f, 60, mount: mount );
	}
}
