namespace GoldSrc.HalfLife;

internal sealed class AmmoPickupLoader( string title, string modelPath, string pool, int amount, int multiplayerBonus = 0, string pickupSound = null, int? studioBody = null ) : ResourceLoader<GameMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var preview = $"mount://{Host.Ident}/{modelPath}.vmdl";
		var model = Model.Load( preview );
		var ammo = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/ammo/{pool}.ammo" );
		if ( model is not { IsError: false } || ammo is null ) return null;

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "PreviewModel", preview );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = AmmoPickup.Create( global::Transform.Zero, model, ammo, amount, title, multiplayerBonus );
			root.NetworkMode = NetworkMode.Object;
			if ( studioBody is { } body )
				root.GetComponent<ModelRenderer>( true ).SetBodyGroup( "studio", body );
			if ( pickupSound is not null )
			{
				var pickup = root.GetComponent<AmmoPickup>( true );
				pickup.SoundMount = Host.Ident;
				pickup.PickupSound = pickupSound;
			}
		}
		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
