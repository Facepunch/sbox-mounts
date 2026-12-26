using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
namespace SourceEngine2.CounterStrike2;

public sealed class Source2Wick : Component
{
	[Property] public GameObject Effect { get; set; }
	[Property] public float Height { get; set; }

	private GameObject flame;

	protected override void OnEnabled()
	{
		flame = Effect?.Clone( WorldPosition );
		if ( !flame.IsValid() )
			return;

		flame.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		flame.Parent = GameObject;
		flame.LocalPosition = Vector3.Up * Height;
	}

	protected override void OnDisabled() => flame?.Destroy();

	protected override void OnPreRender()
	{
		if ( !flame.IsValid() || GetComponentInChildren<SkinnedModelRenderer>() is not { } renderer
			|| renderer.GetBoneObject( "molotov_rag_jiggle" ) is not { } rag )
			return;

		var view = GetComponent<Source2ViewModel>();
		flame.WorldPosition = rag.WorldPosition;
		foreach ( var sprite in flame.GetComponentsInChildren<ParticleSpriteRenderer>() )
			sprite.RenderOptions.Overlay = renderer.RenderOptions.Overlay;
	}
}
