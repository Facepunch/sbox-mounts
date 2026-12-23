namespace BlackOps2;

/// <summary>The arms with something that isn't a weapon, in front of the player's own eyes. Whatever they hold is out of sight until it's over.</summary>
[Hide]
public sealed class HandsView : Component
{
	PlayerController _player;
	GunKind _kind;
	GunClip _clip;
	SkinnedModelRenderer _renderer;
	BaseCombatWeapon _put;
	TimeSince _started;
	int _nextCue;
	bool _ready;
	/// <summary>Stays at the end of its animation until there is another one.</summary>
	bool _holds;
	/// <summary>How long it takes, or 0 for as long as its animation.</summary>
	float _takes;
	/// <summary>Where things that take longer are held until they are used.</summary>
	const float HoldAt = 1.33f;

	static HandsView _shown;
	internal static bool IsBusy( PlayerController player ) => _shown.IsValid() && _shown._player == player;

	internal static HandsView Current( PlayerController player ) => IsBusy( player ) ? _shown : null;

	/// <summary>They just carry it, and can do most other things.</summary>
	internal static bool IsCalm( PlayerController player ) => IsBusy( player ) && _shown._holds && _shown._clip.Loops;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <param name="takes">Stays until someone puts it away, and is used in the end of this time.</param>
	internal static HandsView Show( PlayerController player, GunKind kind, GunAction action, float takes = 0, bool holds = false )
	{
		PutAway();
		if ( kind is null || !kind.Clips.TryGetValue( action, out var clip ) ) return null;
		var place = new GameObject( player.GameObject, true, "Hands" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		place.Tags.Add( "firstperson", "viewmodel" );
		var view = _shown = place.AddComponent<HandsView>();
		(view._player, view._kind, view._clip, view._takes, view._holds) = (player, kind, clip, takes, holds);
		var renderer = view._renderer = place.AddComponent<SkinnedModelRenderer>( false );
		renderer.UseAnimGraph = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		view._started = 0;
		_ = view.Load();
		return view;
	}

	/// <summary>Do something else with it, and put it away after that.</summary>
	internal void Go( GunAction action, bool holds = false )
	{
		_holds = holds;
		if ( !_kind.Clips.TryGetValue( action, out var clip ) ) clip = _clip;
		if ( clip == _clip && clip.Loops ) return;
		_clip = clip;
		_started = 0;
		_nextCue = 0;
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

	/// <summary>How far into the animation it is.</summary>
	float Moment
	{
		get
		{
			if ( _takes == 0 ) return _clip.Loops ? _started % _clip.Length : _started;
			if ( _takes < _clip.Length ) return _started * _clip.Length / _takes;
			return MathF.Max( MathF.Min( _started, HoldAt ), _clip.Length - MathF.Max( 0, _takes - _started ) );
		}
	}

	protected override void OnUpdate()
	{
		if ( _clip is null ) return;
		while ( _nextCue < _clip.Cues.Length && Moment >= _clip.Cues[_nextCue].Time ) Mount?.Sounds?.PlayFlat( _clip.Cues[_nextCue++].Sound );
		if ( _takes == 0 && !_holds && _started >= _clip.Length || !_player.IsValid() )
		{
			PutAway();
			return;
		}
		if ( !_ready || !_renderer.Animation.IsValid ) return;
		_renderer.Animation.Parameters.Set( ClipGraph.State, _clip.Name );
		_renderer.Animation.Parameters.Set( ClipGraph.TimeOf( _clip.Name ), Math.Clamp( Moment / _clip.Length, 0, 1 ) );
	}

	/// <summary>Called right before drawing, when the camera is where it stays.</summary>
	internal static void Place( CameraComponent camera )
	{
		if ( _shown.IsValid() && camera.IsValid() ) _shown.Follow( camera );
	}

	void Follow( CameraComponent camera )
	{
		var held = _player.GetComponent<BaseInventoryComponent>()?.ActiveItem as BaseCombatWeapon;
		if ( held != _put )
		{
			Return();
			_put = held;
		}
		// Our own guns hide by themselves
		if ( _put is { IsValid: true } and not Gun && _put.ViewModel.IsValid() ) _put.ViewModel.Enabled = false;
		_renderer.Enabled = _ready && !_player.ThirdPerson;
		WorldTransform = new Transform( camera.WorldPosition, camera.WorldRotation, new Vector3( GunView.DepthOf( camera, camera.FieldOfView, Gun.GameFov ), 1, 1 ) );
	}

	void Return()
	{
		if ( _put.IsValid() && _put.ViewModel.IsValid() ) _put.ViewModel.Enabled = true;
		if ( _put is Gun { IsValid: true } gun ) gun.TakeUp();
		_put = null;
	}

	protected override void OnDestroy() => Return();
}
