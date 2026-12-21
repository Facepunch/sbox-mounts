namespace Quake;

[Hide]
public sealed class MonsterCorpse : Component
{
	internal string MapTarget;
	internal float Health;
	internal string Head;

	internal bool Bite()
	{
		Health -= Game.Random.Float( 7, 12 );
		if ( Health >= -200 ) return false;
		if ( Head is not null && Model.Load( Head ) is { IsError: false } model )
		{
			var head = Gib.Throw( model, WorldTransform, -15, NetworkMode.Object );
			if ( Networking.IsActive ) head.NetworkSpawn();
		}
		GameObject.Destroy();
		return true;
	}
}
