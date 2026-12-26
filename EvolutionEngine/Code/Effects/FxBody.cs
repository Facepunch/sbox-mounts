namespace EvolutionEngine;

/// <summary>
/// A layer over a whole character, such as the flames on someone who burns. The game projects it on the character. Here it is the
/// same model once more, a little larger and with another material.
/// </summary>
public sealed class FxBody : FxElement
{
	const float FadeTime = 0.3f;
	/// <summary>Characters of the Sandbox game have a model for each piece of clothing.</summary>
	const int MostModels = 10;

	readonly List<(GameObject Host, SkinnedModelRenderer Renderer, SkinnedModelRenderer Source)> _layers = [];
	float _shown;
	bool _finished;

	/// <inheritdoc/>
	public override bool IsDone => _finished && _shown <= 0;

	/// <inheritdoc/>
	public override void Finish() => _finished = true;

	internal override bool Setup( FxContext context, FxData data )
	{
		if ( context.Body is not { Count: > 0 } body || FxMaterials.Body( context.Mount, data.Link( "Material" ) ) is not { } material ) return false;
		foreach ( var source in body.Where( x => x.IsValid() && x.Active && x.Model is { IsError: false } ).Take( MostModels ) )
		{
			// As a child of the original it is hidden along with it, such as from the player who looks through its eyes.
			var host = new GameObject( source.GameObject, false, "effect_body" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden };
			var renderer = host.AddComponent<SkinnedModelRenderer>();
			renderer.Model = source.Model;
			renderer.BodyGroups = source.BodyGroups;
			renderer.UseAnimGraph = false;
			renderer.BoneMergeTarget = source;
			renderer.MaterialOverride = material;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			renderer.Tint = Color.Transparent;
			host.Enabled = true;
			_layers.Add( (host, renderer, source) );
		}
		return _layers.Count > 0;
	}

	protected override void OnUpdate()
	{
		if ( !Active ) return;
		_shown = _shown.Approach( _finished ? 0 : Intensity.Clamp( 0, 1 ), Time.Delta / FadeTime );
		foreach ( var (host, renderer, source) in _layers )
		{
			if ( !renderer.IsValid() ) continue;
			host.Enabled = source.IsValid() && source.Active && source.RenderType != ModelRenderer.ShadowRenderType.ShadowsOnly;
			renderer.Tint = Color.White.WithAlpha( _shown );
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var (host, _, _) in _layers )
			if ( host.IsValid() ) host.Destroy();
		_layers.Clear();
	}
}
