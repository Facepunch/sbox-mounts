namespace Descent;

// A joining client receives mounted prefab references in the initial snapshot.
// Load the local archives before the snapshot, without opening the spawn menu.
internal sealed class DescentSceneAssets : GameObjectSystem<DescentSceneAssets>, ISceneLoadingEvents
{
	public DescentSceneAssets( Scene scene ) : base( scene ) { }

	async Task ISceneLoadingEvents.OnLoad( Scene scene, SceneLoadOptions options, LoadingContext context )
	{
		if ( scene.IsEditor || !Networking.IsClient || GameMount.Current?.Pig != null ) return;
		var mount = await Sandbox.Mounting.Directory.Mount( "descent" );
		Log.Info( $"Descent guest assets ready {mount?.IsMounted == true && GameMount.Current?.Pig != null}" );
	}
}
