namespace IWEngine.WorldAtWar;

/// <summary>The arms with something that isn't a weapon, such as a bottle. Whatever their owner holds is out of sight until it's over.</summary>
[Hide]
public sealed class HandsView : Component
{
	PlayerController _player;
	GunKind _kind;
	GunClip _clip;
	SkinnedModelRenderer _renderer;
	TimeSince _started;
	int _nextCue;
	bool _ready;

	static HandsView _shown;
	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal static bool IsBusy( PlayerController player ) => _shown.IsValid() && _shown._player == player;

	/// <summary>Play its only animation once.</summary>
	internal static void Show( PlayerController player, GunKind kind )
	{
		PutAway();
		if ( kind is null || !kind.Clips.TryGetValue( GunAction.Raise, out var clip ) ) return;
		var place = new GameObject( player.GameObject, true, "Hands" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		place.Tags.Add( "firstperson", "viewmodel" );
		var view = _shown = place.AddComponent<HandsView>();
		(view._player, view._kind, view._clip) = (player, kind, clip);
		var renderer = view._renderer = place.AddComponent<SkinnedModelRenderer>( false );
		renderer.UseAnimGraph = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		ViewArms.Add( Mount, renderer, player );
		view._started = 0;
		_ = view.Load();
	}

	internal static void PutAway()
	{
		if ( _shown.IsValid() ) _shown.GameObject.Destroy();
		_shown = null;
	}

	async Task Load()
	{
		var (model, graph) = await _kind.LoadViewAsync();
		if ( !this.IsValid() || !_renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		_renderer.Model = model;
		_renderer.Animation.Graph = graph;
		_ready = true;
	}

	protected override void OnUpdate()
	{
		if ( _clip is null ) return;
		while ( _nextCue < _clip.Cues.Length && _started >= _clip.Cues[_nextCue].Time ) Mount?.Sounds?.PlayFlat( _clip.Cues[_nextCue++].Sound );
		if ( _started >= _clip.Length || !_player.IsValid() )
		{
			PutAway();
			return;
		}
		if ( !_ready || !_renderer.Animation.IsValid ) return;
		_renderer.Animation.Parameters.Set( ClipGraph.State, _clip.Name );
		_renderer.Animation.Parameters.Set( ClipGraph.TimeOf( _clip.Name ), Math.Clamp( _clip.At( _started ), 0, 1 ) );
	}

	/// <summary>Called right before drawing, when the camera is where it stays.</summary>
	internal static void Place( CameraComponent camera )
	{
		if ( !_shown.IsValid() || !camera.IsValid() || !_shown._player.IsValid() ) return;
		_shown._renderer.Enabled = _shown._ready && !_shown._player.ThirdPerson;
		_shown.WorldTransform = new Transform( camera.WorldPosition, camera.WorldRotation, new Vector3( GunView.DepthOf( camera, camera.FieldOfView, Held.GameFov ), 1, 1 ) );
	}

	protected override void OnDestroy()
	{
		if ( _player.IsValid() && _player.GetComponent<BaseInventoryComponent>()?.ActiveItem is Held { IsValid: true } held ) held.TakeUp();
	}
}
