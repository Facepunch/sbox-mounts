using Sandbox.UI;

namespace IWEngine;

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

	IWMount _game;
	Action<Vector2> _click;
	Action<float> _scroll;
	Func<ISoldier, IGunInfo> _gunOf;

	/// <summary>Where they stand, seen from the picture.</summary>
	internal Vector3 StandsAt = new( 200, -20, -42 );
	internal float Faces = 154;
	/// <summary>Who to show.</summary>
	internal ISoldier Person { get; set; }
	/// <summary>The picture of them, or null while there isn't one.</summary>
	internal Texture View => _person.IsValid() && _view is { IsDeleting: false } ? _view.RenderTexture : null;

	/// <param name="click">What to do when someone clicks somewhere.</param>
	/// <param name="gunOf">What to put in their hands.</param>
	/// <param name="scroll">What to do when someone turns the wheel.</param>
	internal static LobbyScreen Open( Scene scene, IWMount game, Action<Vector2> click, Func<ISoldier, IGunInfo> gunOf, Action<float> scroll = null )
	{
		using var _ = scene.Push();
		var screen = new GameObject( true, "Lobby" ) { Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved };
		screen.AddComponent<ScreenPanel>().ZIndex = Above;
		var lobby = screen.AddComponent<LobbyScreen>();
		(lobby._game, lobby._click, lobby._gunOf, lobby._scroll) = (game, click, gunOf, scroll);
		return lobby;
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
			if ( _model is not null ) _ = Dress( _model, _gunOf( kind ) );
		}
		if ( !_person.IsValid() ) return;
		_person.GameObject.Enabled = kind is not null;
		if ( _clips is null || !_person.Animation.IsValid || !_clips.Poses.TryGetValue( Pose.Stand, out var clip ) || clip.Duration <= 0 ) return;
		_person.Animation.Parameters.Set( SoldierGraph.Pose, clip.Name );
		_person.Animation.Parameters.Set( ClipGraph.TimeOf( clip.Name ), RealTime.Now % clip.Duration / clip.Duration );
		if ( _gun.IsValid() && _person.TryGetBoneTransform( HandBone, out var hand ) ) _gun.WorldTransform = hand.WithScale( 1 );
	}

	async Task Dress( string path, IGunInfo kind )
	{
		var clips = _game.Moves.GetValueOrDefault( Hold.Rifle );
		var model = await PreparedModel.LoadAsync( path );
		var graph = clips is null ? null : await clips.LoadAsync();
		var gun = kind is not null ? await kind.LoadWorldAsync() : null;
		if ( !this.IsValid() || _model != path || !model.IsValid() || model.IsError || _view is not { IsDeleting: false } ) return;
		if ( !_person.IsValid() )
		{
			using var _ = _view.RenderScene.Push();
			_person = new GameObject( true, "Person" ) { WorldPosition = StandsAt, WorldRotation = Rotation.FromYaw( Faces ) }.AddComponent<SkinnedModelRenderer>();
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
		if ( e.MouseButton == MouseButtons.Left ) _click( Mouse.Position );
		e.StopPropagation();
	}

	protected override void OnMouseWheel( Vector2 value ) => _scroll?.Invoke( value.y );
}
