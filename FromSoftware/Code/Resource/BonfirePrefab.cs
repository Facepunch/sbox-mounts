namespace FromSoftware;

/// <summary>A bonfire to put anywhere.</summary>
class BonfirePrefab : ResourceLoader<GameMount>
{
	public const string ResourcePath = "entities/items/bonfire.prefab";

	PrefabFile _prefab;

	/// <summary>Sandbox lists it with the things of mounted games.</summary>
	public BonfirePrefab() => Tags.Add( "item" );

	protected override object Load()
	{
		if ( Host.LoadModel( Bonfire.Source ) is not { IsError: false } model ) return null;
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", "Bonfire" )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", model.ResourcePath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Bonfire" ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );
			root.AddComponent<ModelRenderer>().Model = model;
			var collider = root.AddComponent<ModelCollider>();
			(collider.Model, collider.Static) = (model, true);
			root.AddComponent<Bonfire>();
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
