namespace IWEngine.ModernWarfare2;

/// <summary>Puts a gun in the spawn menu.</summary>
sealed class GunPrefab( GunKind kind ) : ResourceLoader<BaseGameMount>
{
	PrefabFile _prefab;

	// The model isn't loaded here, as that would hold up the game: guns load their own when they spawn
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", kind.WorldModelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, kind.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );

			Held gun = kind.IsKnife ? root.AddComponent<Knife>() : kind.IsGrenade || GunKind.IsDevice( kind.Id ) ? root.AddComponent<Throwable>() : root.AddComponent<Gun>();
			// Hidden until it has a model, as empty renderers show a white box
			gun.Loose = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>( false );
			gun.Configure( kind );

			var box = root.AddComponent<BoxCollider>();
			box.Center = kind.WorldBounds.Center;
			box.Scale = kind.WorldBounds.Size;
			root.AddComponent<Rigidbody>();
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
