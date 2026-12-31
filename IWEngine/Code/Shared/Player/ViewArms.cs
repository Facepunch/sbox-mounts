namespace IWEngine;

/// <summary>The arms that hold a gun in first person. They move with the bones of the gun's own model, so everyone can have their own.</summary>
[Hide]
public sealed class ViewArms : Component
{
	SkinnedModelRenderer _view, _arms;
	PlayerController _player;
	IWMount _game;
	/// <summary>Always these, or null for those of the player.</summary>
	string _own;
	string _model;
	bool _ready;

	/// <summary>The parts of a model of arms that can be hidden, where a game has guns for both hands.</summary>
	internal const string LeftArm = "left_arm", RightArm = "right_arm";
	/// <summary>Which arm to show: 0 for both, 1 for the left one and 2 for the right one.</summary>
	int _side;

	/// <summary>Someone has a gun in each hand, so each view gets an arm.</summary>
	internal void Share( SkinnedModelRenderer left )
	{
		Add( _game, left, _player, _own )._side = 1;
		_side = 2;
		ShowSide();
	}

	void ShowSide()
	{
		if ( _side == 0 || !_arms.IsValid() || !_arms.Model.IsValid() ) return;
		_arms.SetBodyGroup( LeftArm, _side == 2 ? 1 : 0 );
		_arms.SetBodyGroup( RightArm, _side == 1 ? 1 : 0 );
	}

	internal static void Add( IWMount game, SkinnedModelRenderer view, PlayerController player ) => Add( game, view, player, null );
	internal static void Add( IWMount game, SkinnedModelRenderer view, string hands ) => Add( game, view, null, hands ?? game?.UsualHands );

	static ViewArms Add( IWMount game, SkinnedModelRenderer view, PlayerController player, string own )
	{
		var place = new GameObject( view.GameObject, true, "Arms" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var renderer = place.AddComponent<SkinnedModelRenderer>( false );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.BoneMergeTarget = view;
		var arms = place.AddComponent<ViewArms>();
		(arms._game, arms._view, arms._arms, arms._player, arms._own) = (game, view, renderer, player, own);
		arms.Choose();
		return arms;
	}

	void Choose()
	{
		var model = _own ?? _game?.SoldierFor( _player )?.HandsPath ?? _game?.UsualHands;
		if ( model == _model ) return;
		_model = model;
		_ = Load( model );
	}

	async Task Load( string path )
	{
		var model = await PreparedModel.LoadAsync( path );
		if ( !this.IsValid() || !_arms.IsValid() || _model != path || !model.IsValid() || model.IsError ) return;
		_arms.Model = model;
		ShowSide();
		_ready = true;
	}

	protected override void OnUpdate() => Choose();

	protected override void OnPreRender()
	{
		if ( _arms.IsValid() ) _arms.Enabled = _ready && _view is { IsValid: true, Enabled: true };
	}
}
