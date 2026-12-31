namespace WorldAtWar;

/// <summary>The arms that hold a gun in first person. They move with the bones of the gun's own model, so everyone can have their own.</summary>
[Hide]
public sealed class ViewArms : Component
{
	SkinnedModelRenderer _view, _arms;
	PlayerController _player;
	string _model;
	bool _ready;

	internal static void Add( SkinnedModelRenderer view, PlayerController player )
	{
		var place = new GameObject( view.GameObject, true, "Arms" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var renderer = place.AddComponent<SkinnedModelRenderer>( false );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.BoneMergeTarget = view;
		var arms = place.AddComponent<ViewArms>();
		(arms._view, arms._arms, arms._player) = (view, renderer, player);
		arms.Choose();
	}

	void Choose()
	{
		var model = SurvivorSystem.Of( _player )?.ArmsModel ?? SurvivorKind.UsualArms;
		if ( model == _model ) return;
		_model = model;
		_ = Load( model );
	}

	async Task Load( string path )
	{
		var model = await SurvivorKind.LoadAsync( path );
		if ( !this.IsValid() || !_arms.IsValid() || _model != path || !model.IsValid() || model.IsError ) return;
		_arms.Model = model;
		_ready = true;
	}

	protected override void OnUpdate() => Choose();

	protected override void OnPreRender()
	{
		if ( _arms.IsValid() ) _arms.Enabled = _ready && _view is { IsValid: true, Enabled: true };
	}
}
