using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2;

internal sealed class CaffeinergyPrefab( string title, string mesh, string icon, string sound ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string mount = $"mount://{Host.Ident}";
		string path = $"{mount}/models/{mesh}.vmdl";
		if ( Model.Load( path ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var renderer = root.AddComponent<ModelRenderer>();
			renderer.Model = model;
			var box = root.AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			root.AddComponent<Rigidbody>();
			var item = root.AddComponent<Caffeinergy>();
			item.PickupRenderer = renderer;
			item.UsesAmmo = false;
			item.UsesClips = false;
			item.PrimaryAutomatic = false;
			item.DisplayName = title;
			item.DisplayIcon = Texture.Load( $"{mount}/textures/{icon}.vtex" );
			item.DrinkSoundPath = $"{mount}/sounds/{sound}.vsnd";
		}
		return builder.Create();
	}
}
