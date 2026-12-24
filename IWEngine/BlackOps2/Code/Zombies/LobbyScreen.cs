using BlackOps2.Formats;
using Sandbox.UI;

namespace BlackOps2;

/// <summary>The burning globe behind the lobby, and whoever the player is in front of it. It has a scene of its own.</summary>
[Hide]
public sealed class LobbyScreen : PanelComponent
{
	/// <summary>Panels that can't be seen at all don't get drawn.</summary>
	const float Unseen = 0.004f;
	const int Above = 890, Rings = 32, Slices = 64;
	const float GlobeSize = 105, GlobeFar = 330, FieldOfView = 50, TurnTime = 5, Tilt = 0.9f, BackFar = 900;
	/// <summary>How far to the side the globe is, on the first page and while a map is picked.</summary>
	const float GlobeAside = -38, GlobeMiddle = -48;
	static Vector3 Standing => new( 128, -14, -44 );

	ScenePanel _view;
	CameraComponent _camera;
	GameObject _globe;
	SkinnedModelRenderer _person;
	SoldierClips _clips;
	string _model;
	readonly List<Model> _models = [];

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal bool IsReady => _camera.IsValid() && _view is { IsDeleting: false };
	internal Texture View => _view.RenderTexture;
	/// <summary>The place that's turned to the front.</summary>
	internal LobbyPlace Target { get; set; }
	internal Soldier Person { get; set; } = Soldier.Avatar;
	internal bool ShowsPerson { get; set; }

	internal static LobbyScreen Open( Scene scene )
	{
		using var _ = scene.Push();
		var screen = new GameObject( true, "Black Ops II Lobby" ) { Flags = GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved };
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
		Furnish();
	}

	void Furnish()
	{
		if ( Mount is not { IsMounted: true } mount ) return;
		using var _ = _view.RenderScene.Push();
		_camera = new GameObject( true, "Camera" ).AddComponent<CameraComponent>();
		_camera.FieldOfView = FieldOfView;
		_camera.BackgroundColor = Color.Black;
		_camera.ZNear = 5;
		_camera.ZFar = 2000;
		new GameObject( true, "Fill" ).AddComponent<AmbientLight>().Color = new Color( 0.22f, 0.2f, 0.24f );
		Sun( new Vector3( 1, -0.7f, -0.6f ), new Color( 2.4f, 1.7f, 1.2f ) );
		Sun( new Vector3( -0.6f, 0.9f, -0.2f ), new Color( 1.5f, 0.45f, 0.2f ) );

		_globe = Shape( "globe", Globe(), mount.Materials.CreatePlain( Picture( mount, "ui_globe_zm" ), "lobby_globe", 2.2f ) );
		_globe.WorldPosition = new Vector3( GlobeFar, GlobeAside, 0 );
		float high = BackFar * MathF.Tan( (FieldOfView / 2).DegreeToRadian() ) * 1.1f;
		var back = Shape( "sky", Wall( high * 1.1f, high ), mount.Materials.CreatePlain( Picture( mount, "menu_zm_background_main" ), "lobby_sky", 0.4f ) );
		back.WorldPosition = new Vector3( BackFar, 0, 0 );
	}

	static Texture Picture( GameMount mount, string name ) => Texture.Load( HudPicture.UrlOf( mount, name ) );

	static void Sun( Vector3 way, Color color )
	{
		var sun = new GameObject( true, "Sun" ) { WorldRotation = Rotation.LookAt( way ) }.AddComponent<DirectionalLight>();
		sun.LightColor = color;
		sun.Shadows = false;
	}

	GameObject Shape( string name, ModelPiece piece, Material material )
	{
		var model = Model.Builder.WithName( $"mount://{GameMount.Id}/lobby/{name}.vmdl" ).AddMesh( piece.ToMesh( material ) ).Create();
		_models.Add( model );
		var thing = new GameObject( true, name );
		thing.AddComponent<ModelRenderer>().Model = model;
		return thing;
	}

	/// <summary>Where a place on earth is, on a ball of size one.</summary>
	static Vector3 PointOf( float latitude, float longitude )
	{
		float up = latitude.DegreeToRadian(), around = longitude.DegreeToRadian();
		return new Vector3( MathF.Cos( up ) * MathF.Cos( around ), MathF.Cos( up ) * MathF.Sin( around ), MathF.Sin( up ) );
	}

	static ModelPiece Globe()
	{
		var points = new List<ModelVertex>();
		var corners = new List<int>();
		for ( int y = 0; y <= Rings; y++ )
			for ( int x = 0; x <= Slices; x++ )
			{
				float u = x / (float)Slices, v = y / (float)Rings;
				var way = PointOf( 90 - v * 180, u * 360 - 180 );
				points.Add( new() { Position = way * GlobeSize, Normal = way, Tangent = new Vector4( new Vector3( -way.y, way.x, 0 ).Normal, 1 ), TexCoord = new Vector2( u, v ), Color = Color.White } );
				if ( y == Rings || x == Slices ) continue;
				int a = y * (Slices + 1) + x, b = a + Slices + 1;
				corners.AddRange( [a, b, a + 1, a + 1, b, b + 1] );
			}
		return ModelPiece.Of( points.ToArray(), corners.ToArray() );
	}

	static ModelPiece Wall( float wide, float high )
	{
		ModelVertex At( float x, float y ) => new() { Position = new Vector3( 0, -x * wide, -y * high ), Normal = Vector3.Backward, Tangent = new Vector4( 0, -1, 0, 1 ), TexCoord = new Vector2( x, y ) / 2 + 0.5f, Color = Color.White };
		return ModelPiece.Of( [At( -1, -1 ), At( 1, -1 ), At( 1, 1 ), At( -1, 1 )], [0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2] );
	}

	/// <summary>Where a place is on the screen, or null while it's on the other side.</summary>
	internal Vector2? PointOn( LobbyPlace place )
	{
		if ( !_globe.IsValid() ) return null;
		var at = _globe.WorldTransform.PointToWorld( PointOf( place.Latitude, place.Longitude ) * GlobeSize );
		if ( Vector3.Dot( (at - _globe.WorldPosition).Normal, (_camera.WorldPosition - at).Normal ) < 0.05f ) return null;
		// By hand, as the camera doesn't know its size before it has drawn something
		float far = at.x * MathF.Tan( (FieldOfView / 2).DegreeToRadian() ), half = Screen.Width / 2;
		return new Vector2( half - at.y / far * half, Screen.Height / 2 - at.z / far * half );
	}

	protected override void OnUpdate()
	{
		if ( !_globe.IsValid() ) return;
		if ( Target is { } target )
		{
			var goal = Rotation.FromPitch( -target.Latitude * Tilt ) * Rotation.FromYaw( 180 - target.Longitude );
			float share = 1 - MathF.Exp( -RealTime.Delta * TurnTime );
			_globe.WorldRotation = Rotation.Slerp( _globe.WorldRotation, goal, share );
			_globe.WorldPosition = _globe.WorldPosition.WithY( MathX.Lerp( _globe.WorldPosition.y, ShowsPerson ? GlobeAside : GlobeMiddle, share ) );
		}
		ShowPerson();
	}

	void ShowPerson()
	{
		var path = Mount is { IsMounted: true } mount ? Soldiers.ModelOf( mount, Person ) : null;
		if ( path != _model )
		{
			_model = path;
			if ( path is not null ) _ = Dress( path );
		}
		if ( !_person.IsValid() ) return;
		_person.GameObject.Enabled = ShowsPerson && path is not null;
		if ( _clips is null || !_person.Animation.IsValid || !_clips.Poses.TryGetValue( Pose.Stand, out var clip ) || clip.Duration <= 0 ) return;
		_person.Animation.Parameters.Set( SoldierGraph.Pose, clip.Name );
		_person.Animation.Parameters.Set( ClipGraph.TimeOf( clip.Name ), RealTime.Now % clip.Duration / clip.Duration );
	}

	async Task Dress( string path )
	{
		var clips = Mount.Clips.GetValueOrDefault( Hold.Hands );
		var model = await ModelLoader.LoadPreparedAsync( path );
		var graph = clips is null ? null : await clips.LoadAsync();
		if ( !this.IsValid() || _model != path || !model.IsValid() || model.IsError || _view is not { IsDeleting: false } ) return;
		if ( !_person.IsValid() )
		{
			using var _ = _view.RenderScene.Push();
			_person = new GameObject( true, "Person" ) { WorldPosition = Standing, WorldRotation = Rotation.FromYaw( 196 ) }.AddComponent<SkinnedModelRenderer>();
			_person.UseAnimGraph = true;
		}
		_person.Model = model;
		_clips = clips;
		if ( graph is not null ) _person.Animation.Graph = graph;
	}

	protected override void OnMouseDown( MousePanelEvent e )
	{
		if ( e.MouseButton == MouseButtons.Left ) ZombiesMode.Current?.ClickLobby( Mouse.Position );
		e.StopPropagation();
	}

	protected override void OnDestroy()
	{
		_models.Clear();
		base.OnDestroy();
	}
}
