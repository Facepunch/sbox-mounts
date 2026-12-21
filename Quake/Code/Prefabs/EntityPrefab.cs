namespace Quake;

internal abstract class EntityPrefab( string game, string modelFile, string title ) : ResourceLoader<GameMount>
{
	protected string GameDirectory => game;

	protected sealed override object Load()
	{
		var path = Host.AssetPath( game, modelFile, "vmdl" );
		if ( path is null || Model.Load( path ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			Build( go, model, path );
		}
		return builder.Create();
	}

	protected abstract void Build( GameObject go, Model model, string path );
}
