using System.Collections.Generic;
using Sandbox;
using Sandbox.Mounting;

namespace SourceEngine2.CounterStrike2;

sealed class CasingLoader( string modelPath, List<string> sounds ) : ResourceLoader
{
	private PrefabFile prefab;

	protected override object Load()
	{
		if ( Sandbox.Model.Load( modelPath ) is not { IsError: false } model )
			return null;

		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, "Casing" );
			go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
			go.AddComponent<ModelRenderer>().Model = model;
			var solid = go.AddComponent<BoxCollider>();
			solid.Center = model.Bounds.Center;
			solid.Scale = model.Bounds.Size;
			go.AddComponent<Rigidbody>();
			go.Tags.Add( "debris" );
			go.AddComponent<Source2Bounce>().Files = sounds;
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
	}
}
