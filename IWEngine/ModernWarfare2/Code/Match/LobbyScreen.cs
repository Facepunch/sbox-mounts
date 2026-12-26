using Sandbox.UI;

namespace ModernWarfareTwo;

/// <summary>Takes the mouse while the lobby is open, and shows who the player is. Everything else on it is drawn along with the rest of the mode.</summary>
[Hide]
public sealed class LobbyScreen : PanelComponent
{
	const int Above = 890;
	/// <summary>Panels that can't be seen at all don't get drawn.</summary>
	const float Unseen = 0.004f;
	const string HandBone = "tag_weapon_right";

	ScenePanel _view;
	CameraComponent _camera;
	SkinnedModelRenderer _person, _gun;
	SoldierClips _clips;
	string _model;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>Who to show.</summary>
	internal SoldierKind Person { get; set; }
	/// <summary>The picture of them, or null while there isn't one.</summary>
	internal Texture View => _person.IsValid() && _view is { IsDeleting: false } ? _view.RenderTexture : null;

	internal static LobbyScreen Open( Scene scene )
	{
		using var _ = scene.Push();
		var screen = new GameObject( true, "Modern Warfare 2 Lobby" ) { Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved };
		screen.AddComponent<ScreenPanel>().ZIndex = Above;
		return screen.AddComponent<LobbyScreen>();
	}

	protected override void OnTreeFirstBuilt()
	{
		Panel.Style.Width = Panel.Style.Height = Length.Percent( 100 );
		Panel.Style.PointerEvents = PointerEvents.All;
		_view = Panel.AddChild<ScenePanel>();
		_view.Style.Width = _view.Style.Height = Length.Percent( 100 );
		_view.Style.PointerEvents = PointerEvents.None;
		// It's drawn along with the words, which can't go on it here
		_view.Style.Opacity = Unseen;
		using var _ = _view.RenderScene.Push();
		_camera = new GameObject( true, "Camera" ).AddComponent<CameraComponent>();
		_camera.FieldOfView = 50;
		_camera.BackgroundColor = Color.Transparent;
		_camera.ZNear = 5;
		_camera.ZFar = 1000;
		new GameObject( true, "Fill" ).AddComponent<AmbientLight>().Color = new Color( 0.3f, 0.28f, 0.27f );
		Sun( new Vector3( 1, 0.7f, -0.6f ), new Color( 2.6f, 2.2f, 1.7f ) );
		Sun( new Vector3( -0.6f, -0.9f, -0.2f ), new Color( 1.1f, 0.6f, 0.35f ) );
	}

	static void Sun( Vector3 way, Color color )
	{
		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.LookAt( way ) }.AddComponent<DirectionalLight>();
		sun.LightColor = color;
		sun.Shadows = false;
	}

	protected override void OnUpdate()
	{
		var kind = Person;
		if ( kind?.ModelPath != _model )
		{
			_model = kind?.ModelPath;
			if ( _model is not null ) _ = Dress( _model, GunKind.Choices.FirstOrDefault( x => SoldierKind.Fitting( Mount.Soldiers.Where( y => y.Set == kind.Set ).ToArray(), Mount.GetGun( x ) ) == kind ) ?? GunKind.Choices[0] );
		}
		if ( !_person.IsValid() ) return;
		_person.GameObject.Enabled = kind is not null;
		if ( _clips is null || !_person.Animation.IsValid || !_clips.Poses.TryGetValue( Pose.Stand, out var clip ) || clip.Duration <= 0 ) return;
		_person.Animation.Parameters.Set( SoldierGraph.Pose, clip.Name );
		_person.Animation.Parameters.Set( ClipGraph.TimeOf( clip.Name ), RealTime.Now % clip.Duration / clip.Duration );
		if ( _gun.IsValid() && _person.TryGetBoneTransform( HandBone, out var hand ) ) _gun.WorldTransform = hand.WithScale( 1 );
	}

	async Task Dress( string path, string gunName )
	{
		var clips = Mount.Moves.GetValueOrDefault( Hold.Rifle );
		var model = await ModelLoader.LoadPreparedAsync( path );
		var graph = clips is null ? null : await clips.LoadAsync();
		var gun = Mount?.GetGun( gunName ) is { } kind ? await kind.LoadWorldAsync() : null;
		if ( !this.IsValid() || _model != path || !model.IsValid() || model.IsError || _view is not { IsDeleting: false } ) return;
		if ( !_person.IsValid() )
		{
			using var _ = _view.RenderScene.Push();
			_person = new GameObject( true, "Person" ) { WorldPosition = new( 200, -20, -42 ), WorldRotation = Rotation.FromYaw( 154 ) }.AddComponent<SkinnedModelRenderer>();
			_person.UseAnimGraph = true;
			_gun = new GameObject( _person.GameObject, true, "Gun" ).AddComponent<SkinnedModelRenderer>();
		}
		_person.Model = model;
		if ( gun.IsValid() && !gun.IsError ) _gun.Model = gun;
		_clips = clips;
		if ( graph is not null ) _person.Animation.Graph = graph;
	}

	protected override void OnMouseDown( MousePanelEvent e )
	{
		if ( e.MouseButton == MouseButtons.Left ) Match.Current?.Click();
		e.StopPropagation();
	}

	protected override void OnMouseWheel( Vector2 value ) => Match.Current?.Scroll( value.y );
}
