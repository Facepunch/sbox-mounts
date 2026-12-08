using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2;

internal sealed class AmmoPickupPrefab( string mesh, string ammo, int rounds, int multiplayerRounds ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string modelPath = $"mount://{Host.Ident}/models/{mesh}.vmdl";
		var model = Model.Load( modelPath );
		var resource = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/ammo/{ammo}.ammo" );
		if ( model is not { IsError: false } || resource is null ) return null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", resource.Title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, resource.Title ) { NetworkMode = NetworkMode.Object };
			root.AddComponent<ModelRenderer>().Model = model;
			var box = root.AddComponent<BoxCollider>();
			box.Center = model.Bounds.Center;
			box.Scale = model.Bounds.Size;
			root.AddComponent<Rigidbody>();
			var pickup = root.AddComponent<AmmoPickup>();
			pickup.AmmoType = resource;
			pickup.Amount = rounds;
			pickup.MultiplayerAmount = multiplayerRounds;
			pickup.DisplayName = resource.Title;
		}
		return builder.Create();
	}
}
