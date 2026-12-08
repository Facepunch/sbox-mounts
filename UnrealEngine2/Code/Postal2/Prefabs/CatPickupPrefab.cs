using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2;

internal sealed class CatPickupPrefab( string title, string modelPath, string icon, string graph ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string mount = $"mount://{Host.Ident}/";
		if ( Model.Load( mount + modelPath ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", mount + modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = true;
			renderer.Animation.Graph = Graph.Load( mount + graph );
			var collider = root.AddComponent<BoxCollider>();
			collider.Center = model.Bounds.Center;
			collider.Scale = model.Bounds.Size;
			root.AddComponent<Rigidbody>();
			var item = root.AddComponent<CatPickup>();
			item.DisplayName = title;
			item.DisplayIcon = Texture.Load( $"{mount}textures/{icon}.vtex" );
		}
		return builder.Create();
	}
}
