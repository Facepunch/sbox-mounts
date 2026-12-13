using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class GameEnd : MapEntity, ICameraModifier
{
	[ConVar( "hl1_mp_chattime" )] public static int ChatTime { get; set; } = 10;
	[Sync( SyncFlags.FromHost )] public bool Intermission { get; private set; }
	[Sync( SyncFlags.FromHost )] private GameObject Viewpoint { get; set; }
	private TimeSince _started;
	private bool _ready, _requested, _loading;
	private System.IDisposable _inputHook;
	private string _destination;

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || MapState.SoloCampaign || !CanTrigger || !Map.IsValid() || !IsMasterTriggered( activator ) ) return;
		if ( Scene.GetAllComponents<GameEnd>().Any( x => x.Intermission ) ) return;
		var instance = Map.GetComponentInParent<MapInstance>();
		if ( !instance.IsValid() || !instance.IsLoaded ) return;
		_destination = NextMap( Map.SourceMount, Map.CampaignMapPath );
		var views = Scene.GetAllObjects( false ).Where( x => x.Name == "info_intermission" && x.Tags.Has( "map_preview" ) &&
			x.GetComponentInParent<MapInstance>() == instance ).Take( 4 ).ToArray();
		if ( views.Length > 0 ) Viewpoint = views[System.Math.Min( Game.Random.Int( 0, 3 ), views.Length - 1 )];
		_started = 0;
		Intermission = true;
	}

	private static string NextMap( GameMount mount, string current )
	{
		if ( mount?.FindFile( "mapcycle.txt" ) is not { } file ) return current;
		var cycle = new List<string>();
		foreach ( var line in mount.ReadText( file ).Split( '\n' ) )
		{
			var name = line.Split( (char[])null, System.StringSplitOptions.RemoveEmptyEntries ).FirstOrDefault();
			if ( string.IsNullOrEmpty( name ) || !name.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' ) ) continue;
			if ( mount.FindFile( $"maps/{name}.bsp" ) is { } path ) cycle.Add( $"mount://{mount.Ident}/{path}.scene" );
		}
		if ( cycle.Count == 0 ) return current;
		var index = cycle.FindIndex( x => string.Equals( x, current, System.StringComparison.OrdinalIgnoreCase ) );
		return cycle[(index + 1) % cycle.Count];
	}

	protected override void OnUpdate()
	{
		if ( !Intermission || _loading ) return;
		if ( !Application.IsDedicatedServer && _inputHook is null )
		{
			Scene.GetSystem<MessageDisplay>().Show( new TitleMessage
			{
				Text = "Intermission", Color = Color.White, Position = new Vector2( -1, 0.2f ), HoldTime = 2, FadeOut = 0.5f
			} );
			_inputHook = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, ReadInput, nameof( GameEnd ), "Intermission input" );
		}
		if ( !Networking.IsHost || _started <= System.Math.Clamp( ChatTime, 1, 120 ) || (!_ready && _started <= 120) ) return;
		_loading = true;
		LaunchArguments.Map = _destination;
		Game.Load( Game.Ident, keepClients: true );
	}

	private void ReadInput()
	{
		if ( !_requested && (Input.Pressed( "jump" ) || Input.Pressed( "duck" ) ||
			Input.Pressed( "use" ) || Input.Pressed( "attack1" ) || Input.Pressed( "attack2" )) )
		{
			_requested = true;
			ContinueIntermission();
		}
		Input.AnalogMove = Vector3.Zero;
		Input.Clear( "attack1" );
		Input.Clear( "attack2" );
		Input.Clear( "use" );
		Input.Clear( "jump" );
		Input.Clear( "duck" );
	}

	protected override void OnDisabled()
	{
		_inputHook?.Dispose();
		_inputHook = null;
	}

	[Rpc.Host]
	private void ContinueIntermission()
	{
		if ( Intermission ) _ready = true;
	}

	int ICameraModifier.CameraOrder => 300;
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !Intermission || !Viewpoint.IsValid() || camera != Scene.Camera ) return;
		view.Position = Viewpoint.WorldPosition;
		view.Rotation = Viewpoint.WorldRotation;
	}
}
