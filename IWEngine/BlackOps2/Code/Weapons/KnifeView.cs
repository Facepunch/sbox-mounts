namespace BlackOps2;

/// <summary>The arms with a knife that its owner sees while they use it, in front of the gun.</summary>
[Hide]
public sealed class KnifeView : Component
{
	Gun _gun;
	GunKind _kind;
	GunClip _clip;
	SkinnedModelRenderer _renderer;
	TimeSince _started;
	int _nextCue;
	bool _ready, _cuts;

	/// <summary>After a cut the hands are out of sight for a while, so the gun can come back already.</summary>
	const float CutEnd = 0.6f;

	internal bool IsOver => !_gun.IsValid() || _started >= _clip.Length * (_cuts ? CutEnd : 1);

	/// <summary>Start an animation, or null when this knife doesn't have it.</summary>
	internal static KnifeView Show( Gun gun, GunKind kind, GunAction action )
	{
		if ( !kind.Clips.TryGetValue( action, out var clip ) ) return null;
		var place = new GameObject( gun.GameObject, true, "Knife" );
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved | GameObjectFlags.Absolute;
		place.Tags.Add( "firstperson", "viewmodel" );
		var view = place.AddComponent<KnifeView>();
		(view._gun, view._kind, view._clip) = (gun, kind, clip);
		view._cuts = action == GunAction.Slash;
		var renderer = view._renderer = place.AddComponent<SkinnedModelRenderer>( false );
		renderer.UseAnimGraph = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		view._started = 0;
		_ = view.Load();
		return view;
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
		while ( _nextCue < _clip.Cues.Length && _started >= _clip.Cues[_nextCue].Time )
			(Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayFlat( _clip.Cues[_nextCue++].Sound );
		if ( !_ready || !_renderer.IsValid() || !_renderer.Animation.IsValid ) return;
		_renderer.Animation.Parameters.Set( ClipGraph.State, _clip.Name );
		_renderer.Animation.Parameters.Set( ClipGraph.TimeOf( _clip.Name ), Math.Clamp( _started / _clip.Length, 0, 1 ) );
	}

	internal void Place( CameraComponent camera, in CameraView view )
	{
		if ( _ready && _renderer.IsValid() ) _renderer.Enabled = true;
		WorldTransform = GunView.Frame( camera, view, Gun.GameFov );
	}
}
