namespace GoldSrc.OpposingForce;

internal sealed class SporePlantLoader( string modelPath ) : ResourceLoader<GameMount>
{
	private PrefabFile _prefab;

	protected override object Load()
	{
		var preview = $"mount://{Host.Ident}/{modelPath}.vmdl";
		var model = Model.Load( preview );
		var ammo = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/ammo/{SporeLauncher.AmmoPool}.ammo" );
		if ( model is not { IsError: false } || ammo is null ) return null;

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", "Spore Plant" )
			.WithMetadata( "PreviewModel", preview );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Spore Plant" ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			var solid = root.AddComponent<BoxCollider>();
			solid.Static = true;
			solid.Scale = 32;
			var touch = root.AddComponent<BoxCollider>();
			touch.Static = true;
			touch.IsTrigger = true;
			touch.Scale = 34;
			root.AddComponent<SporePlant>().Ammo = ammo;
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
