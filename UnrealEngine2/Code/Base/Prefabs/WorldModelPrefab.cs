using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal class WorldModelPrefab( string modelPath, string[] skins, Transform? placement = null, bool skinned = false ) : ResourceLoader<GameMount>
{
	public string AttackGraph { get; init; }
	protected virtual void Configure( GameObject root, ModelRenderer renderer ) { }
	protected override object Load()
	{
		var model = Model.Load( $"mount://{Host.Ident}/{modelPath}" );
		if ( model is not { IsError: false } ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "World Model" );
			// The holder sets the root transform when it attaches the prefab to its hand.
			var visual = placement is { } transform && transform != Transform.Zero
				? new GameObject( true, "Mesh" ) { Parent = root, LocalTransform = transform } : root;
			ModelRenderer renderer = skinned ? visual.AddComponent<SkinnedModelRenderer>() : visual.AddComponent<ModelRenderer>();
			renderer.Model = model;
			if ( renderer is SkinnedModelRenderer animated )
			{
				animated.UseAnimGraph = AttackGraph is not null;
				if ( animated.UseAnimGraph )
				{
					visual.AddComponent<AnimationSounds>();
					animated.Animation.Graph = Sandbox.Animation.Graph.Load( $"mount://{Host.Ident}/{AttackGraph}" );
					root.AddComponent<BaseWeaponModel>().Renderer = animated;
				}
			}
			ModelSkins.Apply( renderer, Host.Ident, skins );
			Configure( root, renderer );
		}
		return builder.Create();
	}
}
