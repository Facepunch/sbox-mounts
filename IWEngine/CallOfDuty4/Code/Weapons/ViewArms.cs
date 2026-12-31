namespace ModernWarfare;

/// <summary>The arms that hold a gun in first person. They move with the bones of the gun's own model, so everyone can have their own.</summary>
[Hide]
public sealed class ViewArms : Component
{
	SkinnedModelRenderer _view, _arms;
	PlayerController _player;
	/// <summary>Always these, or null for those of the player.</summary>
	string _own;
	string _model;
	bool _ready;

	internal static void Add( SkinnedModelRenderer view, PlayerController player ) => Add( view, player, null );
	internal static void Add( SkinnedModelRenderer view, string hands ) => Add( view, null, hands ?? SoldierKind.UsualHands );

	static void Add( SkinnedModelRenderer view, PlayerController player, string own )
	{
		var place = new GameObject( view.GameObject, true, "Arms" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var renderer = place.AddComponent<SkinnedModelRenderer>( false );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.BoneMergeTarget = view;
		var arms = place.AddComponent<ViewArms>();
		(arms._view, arms._arms, arms._player, arms._own) = (view, renderer, player, own);
		arms.Choose();
	}

	void Choose()
	{
		var model = _own ?? SoldierSystem.Of( _player )?.HandsPath ?? SoldierKind.UsualHands;
		if ( model == _model ) return;
		_model = model;
		_ = Load( model );
	}

	async Task Load( string path )
	{
		var model = await ModelLoader.LoadPreparedAsync( path );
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
